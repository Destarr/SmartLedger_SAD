using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

// A synthetic HTTP handler exercises the actual adapter and query logic without a real model.
using var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();
using var db = new LedgerDb(new DbContextOptionsBuilder<LedgerDb>().UseSqlite(connection).Options);
db.Initialize();
var member = db.Users.Single(x => x.Username == "member");
var actor = new Actor { Current = await Actor.Load(db, member.Id) };
var handler = new FakeHandler();
using var client = new HttpClient(handler) { BaseAddress = new Uri("https://mock.invalid/") };
var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
    ["DEEPSEEK_API_KEY"] = "offline-test-only"
}).Build();
var ai = new DeepSeek(client, config, NullLogger<DeepSeek>.Instance);
var question = new ChatBody("2026年12月家庭餐饮支出");
const string good = """{"metric":"expense","scope":"family","month":"2026-12","category":"餐饮"}""";

foreach (var (name, response) in new Dictionary<string, string> {
    ["valid"] = good, ["timeout"] = "TIMEOUT", ["503"] = "DOWN",
    ["invalid-json"] = "bad", ["empty-choices"] = "EMPTY",
    ["injected-amount"] = good.Replace("}", ",\"amountCents\":42}"),
    ["wrong-scope"] = good.Replace("family", "personal"),
    ["wrong-month"] = good.Replace("2026-12", "2026-11"),
    ["wrong-category"] = good.Replace("餐饮", "交通"),
    ["unsupported-metric"] = good.Replace("expense","delete")
})
{
    handler.Response = response;
    var reply = await Advisor.Chat(question, actor, db, ai, default);
    if (reply.Result?.AmountCents != 12000 || reply.Status != (name == "valid" ? "ok" : "degraded"))
        throw new Exception($"Failed {name}: {reply}");
    Console.WriteLine($"PASS {name} {reply.Status} {reply.Result.AmountCents}");
}
handler.Response = "TIMEOUT";
var ambiguous = await Advisor.Chat(new("2026年12月怎么样"), actor, db, ai, default);
if (ambiguous.Result != null || ambiguous.Status != "clarify") throw new Exception("invented an answer");
Console.WriteLine("PASS ambiguous question during timeout, no amount");

var rows = new List<CsvRow> {
    new(2, new(2026,12,1), "公交", 900, "expense", false),
    new(3, new(2026,12,2), "门诊挂号", 12345, "expense", false)
};
var cats = db.Categories.ToList();
foreach (var (name, response) in new Dictionary<string,string> {
    ["allowed"] = """{"labels":[{"rowId":3,"category":"医疗"}]}""",
    ["wrong-direction"] = """{"labels":[{"rowId":3,"category":"工资"}]}""",
    ["out-of-batch"] = """{"labels":[{"rowId":8,"category":"医疗"}]}""",
    ["timeout"] = "TIMEOUT"
})
{
    handler.Response = response;
    var (labels, status) = await ai.Classify(rows, cats, default);
    if (labels[2] != new Classification(cats.Single(c => c.Name == "交通").Id, "rules") ||
        (name == "allowed" ? labels[3] != new Classification(cats.Single(c => c.Name == "医疗").Id, "deepseek") : labels.ContainsKey(3)))
        throw new Exception($"Failed label check: {name}");
    if (handler.Body.Contains("12345") || handler.Body.Contains("amountCents"))
        throw new Exception("Sent amounts to model");
    Console.WriteLine($"PASS classification {name} {status}");
}

async Task<(Guid Id, ConfirmDto Result)> Import(List<CsvRow> input, string modelResponse)
{
    var batch = new ImportBatch {
        AccountId = db.Accounts.Single(a => a.UserId == actor.Id).Id,
        RowsJson = JsonSerializer.Serialize(input)
    };
    db.Imports.Add(batch);
    await db.SaveChangesAsync();
    db.ChangeTracker.Clear();
    handler.Response = modelResponse;
    var result = await Imports.Confirm(batch.Id, new(input.Select(r => r.RowId).ToArray()), actor, db, ai, default);
    db.ChangeTracker.Clear();
    return (batch.Id, result);
}

var mixed = await Import([.. rows, new(4, new(2026,12,3), "未知", 500, "expense", false)],
    """{"labels":[{"rowId":3,"category":"医疗"},{"rowId":4,"category":null}]}""");
if (mixed.Result != new ConfirmDto(3, 0, 1, "deepseek", 1, 1))
    throw new Exception($"Unexpected counts: {mixed.Result}");
var entries = db.Transactions.AsNoTracking().Where(e => e.ImportBatchId == mixed.Id).OrderBy(e => e.Date).ToList();
if (!entries.Select(e => e.CategorySource).SequenceEqual(["rules", "deepseek", "uncategorized"]))
    throw new Exception("Incorrect per-entry sources");
var edited = await Ledger.UpdateCategory(db, actor, entries[1].Id, new(cats.Single(c => c.Name == "交通").Id));
db.ChangeTracker.Clear();
var cleared = await Ledger.UpdateCategory(db, actor, entries[1].Id, new(null));
db.ChangeTracker.Clear();
var snapshot = db.Imports.Single(x => x.Id == mixed.Id).ResultJson!;
if (edited.CategorySource != "manual" || cleared.CategorySource != "uncategorized" || cleared.CategoryId != null ||
    db.Transactions.Single(e => e.Id == entries[1].Id).CategorySource != "uncategorized" ||
    JsonSerializer.Deserialize<ConfirmDto>(snapshot, JsonSerializerOptions.Web) != mixed.Result)
    throw new Exception("Editing a model label should not alter initial import counts");
Console.WriteLine("PASS rules=1 deepseek=1 uncategorized=1, manual edit and clear preserve snapshot");

var overLimit = await Import(Enumerable.Range(1, 21)
    .Select(i => new CsvRow(i, new(2026,12,15), $"未知项{i}", 1, "expense", false)).ToList(),
    """{"labels":[{"rowId":1,"category":"工资"},{"rowId":2,"category":"不存在"},{"rowId":3,"category":"医疗"},{"rowId":21,"category":"购物"}]}""");
if (overLimit.Result != new ConfirmDto(21, 0, 20, "partial", 0, 1) ||
    db.Transactions.Count(e => e.ImportBatchId == overLimit.Id && e.CategoryId == null && e.CategorySource == "uncategorized") != 20)
    throw new Exception($"Invalid, missing or over-limit category accepted: {overLimit.Result}");
Console.WriteLine("PASS invalid categories, omitted rows and model cap");

var timeout = await Import(rows, "TIMEOUT");
if (timeout.Result != new ConfirmDto(2, 0, 1, "degraded", 1, 0))
    throw new Exception("Model failure should keep rules and leave other rows unclassified");
Console.WriteLine("PASS degraded batch keeps rule counts");

class FakeHandler : HttpMessageHandler
{
    public string Response { get; set; } = "";
    public string Body { get; private set; } = "";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Body = await request.Content!.ReadAsStringAsync(ct);
        if (request.RequestUri!.AbsolutePath != "/chat/completions" || request.Headers.Authorization?.Scheme != "Bearer")
            throw new Exception("Unexpected model request");
        if (Response == "TIMEOUT") throw new TaskCanceledException();
        if (Response == "DOWN") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        return new HttpResponseMessage(HttpStatusCode.OK) {
            Content = Response == "EMPTY" ? JsonContent.Create(new { choices = Array.Empty<object>() })
                : JsonContent.Create(new { choices = new[] { new { message = new { content = Response } } } })
        };
    }
}
