using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Http.Json;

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
    if (labels[2] != cats.Single(c => c.Name == "交通").Id ||
        (name == "allowed" ? labels[3] != cats.Single(c => c.Name == "医疗").Id : labels.ContainsKey(3)))
        throw new Exception($"Failed label check: {name}");
    if (handler.Body.Contains("12345") || handler.Body.Contains("amountCents"))
        throw new Exception("Sent amounts to model");
    Console.WriteLine($"PASS classification {name} {status}");
}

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
