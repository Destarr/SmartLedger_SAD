using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

record ChatBody(string Question);
record Intent(string? Metric, string? Month, string? Scope, string? Category);
record ChatResult(string Month, string Scope, string Metric, string? Category, long AmountCents);
record Reply(string Status, string Answer, ChatResult? Result, string Source);

static class Advisor
{
    const string Hint = "请指定一个月份和收支项目，例如“2026年12月家庭餐饮支出是多少？”";
    static readonly Regex DatePattern = new(@"(?<![0-9])(?:(?<year>[0-9]{4})[年-])?(?<month>1[0-2]|0?[1-9])月|(?<![0-9])[0-9]{4}-(?:0[1-9]|1[0-2])(?![0-9])|本月|这个月|上个月|上月");
    static string MonthOf(Match match, DateTime now)
    {
        if (match.Value.Contains("上")) return now.AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (match.Value is "本月" or "这个月") return now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (!match.Groups["month"].Success) return match.Value;
        var year = match.Groups["year"].Success ? match.Groups["year"].Value : now.Year.ToString();
        return year + "-" + match.Groups["month"].Value.PadLeft(2, '0');
    }

    static Intent? Local(string text, string month, string scope, List<string> categories)
    {
        var remaining = DatePattern.Replace(text, "");
        remaining = Regex.Replace(remaining, "请问|帮我查一下|查一下|我们|我的|我|个人|家庭|全家|家里|的|一共|总共|总计|总|多少|是|钱|元|了|[?？。]", "");
        string? category = null;
        foreach (var name in categories)
        {
            if (!remaining.Contains(name)) continue;
            if (category != null) return null;
            category = name;
            remaining = remaining.Replace(name, "");
        }
        var metric = remaining switch {
            "支出" or "花" or "花费" or "开销" or "消费" or "花掉" => "expense",
            "收入" or "赚" => "income",
            "结余" or "余额" => "balance",
            _ => null
        };
        return metric == null ? null : new(metric, month, scope, category);
    }

    public static async Task<Reply> Chat(ChatBody body, Actor actor, LedgerDb db, DeepSeek ai, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Question) || body.Question.Length > 300)
            throw ApiError.Bad("问题限 1 至 300 字符");
        var text = Regex.Replace(body.Question, @"\s+", "").Replace("吃饭", "餐饮");
        if (Regex.IsMatch(text, "修改|删除|设置|导入|转账|支付|新增|更改|帮我记|他人|别人|其他成员"))
            return new("unsupported", "仅支持授权范围内的月度收支查询。", null, "local");
        var dates = DatePattern.Matches(text);
        if (dates.Count != 1 || Regex.IsMatch(text, "去年|明年|同期|[0-9]日|[0-9]号|季度|上旬|下旬|上半年|下半年"))
            return new("clarify", Hint, null, "local");
        var now = DateTime.Now;
        var month = MonthOf(dates[0], now);
        if (!Ledger.ValidMonth(month)) return new("clarify", Hint, null, "local");
        var scope = Regex.IsMatch(text, "家庭|全家|家里") ? "family" : "personal";
        if (scope == "family" && text.Contains("个人")) return new("clarify", Hint, null, "local");
        var categories = await db.Categories.Where(x => x.Direction == "expense").Select(x => x.Name).ToListAsync(ct);
        categories.Add("待分类");
        var local = Local(text, month, scope, categories);
        var model = await ai.Ask<Intent>(
            """
            仅提取单月总支出 expense、总收入 income、结余 balance 或某类别支出。
            按给定月份、范围解析，类别限候选列表。未指定类别填 null。
            示例 {"metric":"expense","month":"2026-12","scope":"personal","category":"餐饮"}。
            拒绝写操作、其他人私账、多项、额外筛选条件或歧义，返回 {"metric":"unsupported"}。
            """, new { question = body.Question, month, scope, categories }, ct);
        if (model?.Metric == "unsupported") return new("unsupported", Hint, null, "deepseek");
        bool Valid(Intent? v) => v != null && v.Scope == scope && v.Month == month &&
            v.Metric is "expense" or "income" or "balance" &&
            (v.Category == null || (v.Metric == "expense" && categories.Contains(v.Category)));
        var useModel = Valid(model) && (local == null || local == model) &&
            categories.All(c => !text.Contains(c) || model!.Category == c);
        var intent = useModel ? model : local;
        if (intent == null || !Valid(intent))
            return new("clarify", (ai.Enabled ? "无法安全解析。" : "模型未启用。") + Hint, null, "local");

        var report = await Ledger.Report(db, actor, month, scope);
        var (label, amount) = intent.Metric switch {
            "income" => ("收入", report.IncomeCents),
            "balance" => ("结余", report.BalanceCents),
            _ when intent.Category != null => (intent.Category + "支出",
                report.CategoryBreakdown.Find(x => x.Name == intent.Category)?.AmountCents ?? 0L),
            _ => ("总支出", report.ExpenseCents)
        };
        var prefix = useModel ? "" : (ai.Enabled ? "模型不可用或结果无效，使用本地规则。" : "模型未启用，使用本地规则。");
        var range = scope == "family" ? "家庭共享" : "个人";
        return new(useModel ? "ok" : "degraded",
            $"{prefix}{month} {range}{label}为 {(amount / 100m).ToString("F2", CultureInfo.InvariantCulture)} 元。",
            new(month, scope, intent.Metric!, intent.Category, amount), useModel ? "deepseek" : "local");
    }
}
