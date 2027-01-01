using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualBasic.FileIO;

record CsvRow(int RowId, DateOnly Date, string Description, long AmountCents, string Direction, bool Duplicate);
// Only the internal batch snapshot carries the platform identifier.
record SavedRow(int RowId, DateOnly Date, string Description, long AmountCents, string Direction, bool Duplicate,
    string? OrderKey = null) : CsvRow(RowId, Date, Description, AmountCents, Direction, Duplicate);
record RowError(int RowId, string Message);
record PreviewDto(Guid ImportId, List<CsvRow> Rows, List<RowError> Errors);
record ConfirmBody(int[] KeepRowIds);
record ConfirmDto(int ImportedCount, int SkippedCount, int UncategorizedCount, string AiStatus,
    int RuleClassifiedCount, int AiClassifiedCount);

static class Imports
{
    const int MaxRows = 500;
    const int MaxBytes = 1_048_576;

    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/imports/preview", Preview).DisableAntiforgery()
            .WithSummary("预览微信、支付宝或标准 CSV 账单");
        api.MapPost("/imports/{id:guid}/confirm", Confirm)
            .WithSummary("按 keepRowIds 确认有效行，含希望保留的重复行")
            .WithDescription("仅统计本次写入的交易。ruleClassifiedCount + aiClassifiedCount + uncategorizedCount = importedCount。aiStatus 表示批次模型调用状态。人工修改不改变导入统计。");
    }

    static string Decode(byte[] data)
    {
        try { return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException)
        {
            // 支付宝导出的中文 CSV 可能使用 GBK / GB18030。
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            try { return Encoding.GetEncoding("GB18030", EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback).GetString(data); }
            catch (DecoderFallbackException) { throw ApiError.Bad("无法读取账单编码，请另存为 CSV UTF-8"); }
        }
    }

    static async Task<PreviewDto> Preview([FromForm] Guid accountId, IFormFile file, Actor actor, LedgerDb db)
    {
        if (!await db.Accounts.AnyAsync(x => x.Id == accountId && x.UserId == actor.Id)) throw ApiError.Missing();
        if (file.Length is 0 or > MaxBytes) throw ApiError.Bad("CSV 不能为空或超过 1 MiB");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var csv = Decode(buffer.ToArray());
        using var parser = new TextFieldParser(new StringReader(csv));
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        var rows = new List<SavedRow>();
        bool standard;
        var errors = new List<RowError>();
        try
        {
            // 平台账单前有说明文字，按列名查找表头，不依赖固定行号。
            while (!parser.EndOfData && !Regex.IsMatch(parser.PeekChars(32) ?? "", @"^\s*""?(交易时间|date)""?\s*,"))
                parser.ReadLine();
            var header = parser.ReadFields() ?? throw ApiError.Bad("未找到微信、支付宝或标准 CSV 表头");
            standard = header.SequenceEqual(["date", "description", "amount", "direction"]);
            bool wechat = header.Contains("金额(元)");
            int order = Array.IndexOf(header, wechat ? "交易单号" : "交易订单号");
            int product = Array.IndexOf(header, wechat ? "商品" : "商品说明");
            int party = Array.IndexOf(header, "交易对方");
            int amount = Array.IndexOf(header, wechat ? "金额(元)" : "金额");
            int direction = Array.IndexOf(header, "收/支");
            int status = Array.IndexOf(header, wechat ? "当前状态" : "交易状态");
            int[] columns = [product, party, amount, direction, status];
            if (!standard && (header[0] != "交易时间" || columns.Contains(-1)))
                throw ApiError.Bad("请选择微信、支付宝或标准 CSV 账单");
            while (!parser.EndOfData)
            {
                var line = checked((int)parser.LineNumber);
                if (rows.Count + errors.Count >= MaxRows) throw ApiError.Bad("每批最多 500 行");
                var f = parser.ReadFields();
                if (f == null) break;
                string? orderKey = null;
                if (!standard)
                {
                    if (f.Length <= columns.Max())
                    {
                        errors.Add(new(line, "交易字段不完整"));
                        continue;
                    }
                    if (f[direction] is not ("收入" or "支出") || f[status] is "交易关闭" or "支付失败" or "已关闭")
                    {
                        errors.Add(new(line, "不计收支或交易未完成，已跳过"));
                        continue;
                    }
                    // Preserve leading zeros and long IDs. Excel may have rounded scientific notation.
                    var number = order >= 0 && order < f.Length ? f[order].Trim() : "";
                    if (number is not ("" or "/" or "-" or "0") && !Regex.IsMatch(number, @"^[0-9.]+[Ee][+-]?[0-9]+$"))
                        orderKey = (wechat ? "wechat:" : "alipay:") + number;
                    string description = f[product] is "" or "/" or "-" ? f[party] : f[product];
                    f = [f[0].Split(' ')[0], description, f[amount].TrimStart('¥', '￥').Trim(),
                         f[direction] == "收入" ? "income" : "expense"];
                }
                if (f.Length != 4) errors.Add(new(line, "交易字段不完整"));
                else if (!DateOnly.TryParseExact(f[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                             DateTimeStyles.None, out var date) || date.Year == 9999)
                    errors.Add(new(line, "日期不合法，应为 YYYY-MM-DD"));
                else if (string.IsNullOrWhiteSpace(f[1]) || f[1].Length > 200) errors.Add(new(line, "描述限 1 至 200 字符"));
                else if (!Regex.IsMatch(f[2], @"\A[0-9]{1,9}(\.[0-9]{1,2})?\z"))
                    errors.Add(new(line, "金额为非负元数，整数最多九位，小数最多两位"));
                else if (f[3] is not ("income" or "expense")) errors.Add(new(line, "方向应为 income 或 expense"));
                else rows.Add(new(line, date, f[1], (long)(decimal.Parse(f[2], CultureInfo.InvariantCulture) * 100m), f[3], false, orderKey));
            }
        }
        catch (MalformedLineException) { throw ApiError.Bad($"CSV 第 {parser.ErrorLineNumber} 行引号或列格式错误"); }
        if (rows.Count + errors.Count == 0) throw ApiError.Bad("缺少数据行");
        var ledger = db.Transactions.Where(x => x.AccountId == accountId);
        if (standard)
        {
            // Four-column CSV has no order ID. Compare only with existing unkeyed entries.
            var dates = rows.Select(x => x.Date).Distinct().ToArray();
            var existing = await ledger.Where(x => x.OrderKey == null && dates.Contains(x.Date))
                .Select(x => new { x.Date, x.Description, x.AmountCents, x.Direction }).ToListAsync();
            var seen = existing.Select(x => (x.Date, x.Description, x.AmountCents, x.Direction)).ToHashSet();
            rows = rows.Select(x => x with {
                Duplicate = seen.Contains((x.Date, x.Description, x.AmountCents, x.Direction))
            }).ToList();
        }
        else
        {
            var keys = rows.Select(x => x.OrderKey).OfType<string>().Distinct().ToArray();
            var imported = await ledger.Where(x => x.OrderKey != null && keys.Contains(x.OrderKey))
                .Select(x => x.OrderKey).ToHashSetAsync();
            rows = rows.Select(x => x with {
                Duplicate = x.OrderKey != null && imported.Contains(x.OrderKey)
            }).ToList();
        }
        var batch = new ImportBatch { AccountId = accountId, RowsJson = JsonSerializer.Serialize(rows) };
        db.Imports.Add(batch);
        await db.SaveChangesAsync();
        return new(batch.Id, rows.Cast<CsvRow>().ToList(), errors);
    }

    static ApiError Conflict() => new(409, "already_confirmed", "此批次已确认，请刷新交易列表");

    internal static async Task<ConfirmDto> Confirm(Guid id, ConfirmBody body, Actor actor, LedgerDb db,
        DeepSeek ai, CancellationToken ct)
    {
        var batch = await db.Imports.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.Account.UserId == actor.Id, ct) ?? throw ApiError.Missing();
        if (batch.Confirmed) throw Conflict();
        if (body.KeepRowIds == null) throw ApiError.Bad("请明确指定保留行");
        var rows = JsonSerializer.Deserialize<List<SavedRow>>(batch.RowsJson)!;
        var keep = body.KeepRowIds.ToHashSet();
        var selected = rows.Where(x => keep.Contains(x.RowId)).ToList();
        if (selected.Count != body.KeepRowIds.Length) throw ApiError.Bad("存在重复或无效的行号");
        var categories = await db.Categories.ToListAsync(ct);
        var (labels, status) = await ai.Classify(selected.Cast<CsvRow>().ToList(), categories, ct);
        var entries = selected.Select(row => {
            var label = labels.GetValueOrDefault(row.RowId);
            return new Entry {
                OrderKey = row.OrderKey, AccountId = batch.AccountId, ImportBatchId = id, Date = row.Date, Description = row.Description,
                AmountCents = row.AmountCents, Direction = row.Direction, CategoryId = label?.CategoryId,
                CategorySource = label?.Source ?? CategorySources.Uncategorized
            };
        }).ToList();
        var result = new ConfirmDto(entries.Count, rows.Count - entries.Count,
            entries.Count(x => x.CategoryId == null), status,
            entries.Count(x => x.CategorySource == CategorySources.Rules),
            entries.Count(x => x.CategorySource == CategorySources.DeepSeek));
        var snapshot = JsonSerializer.Serialize(result, JsonSerializerOptions.Web);
        // Claim the batch inside the same transaction as the inserts, after any network call.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claimed = await db.Imports.Where(x => x.Id == id && !x.Confirmed)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Confirmed, true).SetProperty(x => x.RowsJson, "[]")
                .SetProperty(x => x.ResultJson, snapshot), ct);
        if (claimed != 1) throw Conflict();
        db.Transactions.AddRange(entries);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
