using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.OpenApi;
using System.Text.Json.Nodes;

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["urls"] == null) builder.WebHost.UseUrls("http://127.0.0.1:5080");
var path = Path.GetFullPath(builder.Configuration["LEDGER_DB"] ?? "data/smartledger.db", builder.Environment.ContentRootPath);
Directory.CreateDirectory(Path.GetDirectoryName(path)!);
var connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true };
builder.Services.AddDbContext<LedgerDb>(o => o.UseSqlite(connection.ToString()));
builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
builder.Services.AddMemoryCache();
builder.Services.AddScoped<Actor>();
builder.Services.AddHttpClient<DeepSeek>(c => {
    c.BaseAddress = new Uri("https://api.deepseek.com/");
    c.Timeout = TimeSpan.FromSeconds(8);
    c.MaxResponseContentBufferSize = 65536;
});
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173").AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddOpenApi(o => o.AddSchemaTransformer((schema, context, _) => {
    if (context.JsonTypeInfo.Type == typeof(EntryDto) && schema.Properties?["categorySource"] is OpenApiSchema source)
    {
        source.Description = "当前分类来源。历史有类别但来源未知为 unknown，无类别为 uncategorized。";
        source.Enum = [JsonValue.Create(CategorySources.Rules), JsonValue.Create(CategorySources.DeepSeek),
            JsonValue.Create(CategorySources.Manual), JsonValue.Create(CategorySources.Uncategorized),
            JsonValue.Create(CategorySources.Unknown)];
    }
    if (context.JsonTypeInfo.Type == typeof(ConfirmDto))
    {
        schema.Examples = [JsonNode.Parse("""
            {"importedCount":5,"skippedCount":2,"uncategorizedCount":1,"aiStatus":"disabled","ruleClassifiedCount":4,"aiClassifiedCount":0}
            """)!];
    }
    return Task.CompletedTask;
}).AddDocumentTransformer((doc, _, _) => {
    doc.Info.Title = "SmartLedger";
    doc.Components ??= new();
    doc.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme> {
        ["Bearer"] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" }
    };
    foreach (var (route, item) in doc.Paths)
        if (route is not ("/api/auth/login" or "/api/auth/register") && item.Operations != null)
            foreach (var op in item.Operations.Values)
                op.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] }];
    return Task.CompletedTask;
}));
var app = builder.Build();
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<LedgerDb>().Initialize();
app.UseCors();
app.UseStatusCodePages(async s => {
    var response = s.HttpContext.Response;
    await response.WriteAsJsonAsync(new ErrorDto("http_" + response.StatusCode, "请求格式、路径或参数错误"));
});
app.Use(async (ctx, next) => {
    try
    {
        var request = ctx.Request;
        if (request.Path.StartsWithSegments("/api") &&
            ctx.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() == null)
        {
            var header = request.Headers.Authorization.ToString();
            var cache = ctx.RequestServices.GetRequiredService<IMemoryCache>();
            if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                !cache.TryGetValue<Guid>("login:" + header[7..], out var id))
                throw new ApiError(401, "unauthorized", "请重新登录");
            var actor = ctx.RequestServices.GetRequiredService<Actor>();
            actor.Current = await Actor.Load(ctx.RequestServices.GetRequiredService<LedgerDb>(), id);
        }
        await next();
    }
    catch (ApiError e)
    {
        ctx.Response.StatusCode = e.Status;
        await ctx.Response.WriteAsJsonAsync(new ErrorDto(e.Code, e.Message));
    }
    catch (Exception e) when (e is BadHttpRequestException or InvalidDataException)
    {
        ctx.Response.StatusCode = e is BadHttpRequestException b ? b.StatusCode : 400;
        await ctx.Response.WriteAsJsonAsync(new ErrorDto("invalid_request", "请求格式或参数错误"));
    }
});
app.MapOpenApi();
var api = app.MapGroup("/api");
foreach (var status in new[] { 400, 401, 403, 404, 409 })
    api.WithMetadata(new ProducesResponseTypeMetadata(status, typeof(ErrorDto), ["application/json"]));
api.MapPost("/auth/login", async (Login body, LedgerDb db, IMemoryCache cache) => {
    var username = Membership.Normalize(body.Username);
    var user = await db.Users.SingleOrDefaultAsync(x => x.Username == username);
    if (user == null || string.IsNullOrEmpty(body.Password) || body.Password.Length > 128 ||
        new PasswordHasher<User>().VerifyHashedPassword(user, user.PasswordHash, body.Password) == PasswordVerificationResult.Failed)
        throw new ApiError(401, "login_failed", "用户名或密码错误");
    return await Membership.SignIn(db, cache, user.Id);
}).AllowAnonymous().WithSummary("登录并获取 8 小时有效的 Bearer 令牌");
Membership.Map(api);
api.MapGet("/auth/me", (Actor actor) => actor.Current).WithSummary("当前用户与家庭角色");
api.MapGet("/accounts", (Actor actor, LedgerDb db) => db.Accounts.Where(x => x.UserId == actor.Id)
    .Select(x => new Named(x.Id, x.Name)).ToListAsync()).WithSummary("个人记账账户");
api.MapGet("/categories", (LedgerDb db) => db.Categories.OrderBy(x => x.Name).ToListAsync())
    .WithSummary("收入与支出类别");
api.MapGet("/family", async (Actor actor, LedgerDb db) => {
    var family = await db.Families.SingleOrDefaultAsync(x => x.Id == actor.FamilyId)
        ?? throw Membership.FamilyChanged();
    var members = await (from m in db.Members join u in db.Users on m.UserId equals u.Id
                         where m.FamilyId == actor.FamilyId select new MemberDto(u.Id, u.Name, m.Role)).ToListAsync();
    return new FamilyDto(family, members, actor.Current.Role);
}).WithSummary("家庭成员和当前角色");
Ledger.Map(api);
Imports.Map(api);
api.MapPost("/ai/chat", Advisor.Chat).WithSummary("只读问答，金额来自授权账本");
app.Run();

record ErrorDto(string Code, string Message);
record Login(string Username, string Password);
record LoginResult(string Token, UserInfo User);
record UserInfo(Guid Id, string Name, Guid FamilyId, string FamilyName, string Role);
record Named(Guid Id, string Name);
record MemberDto(Guid Id, string Name, string Role);
record FamilyDto(Family Family, List<MemberDto> Members, string Role);

class Actor
{
    public UserInfo Current { get; set; } = null!;
    public Guid Id => Current.Id;
    public Guid FamilyId => Current.FamilyId;
    public static Task<UserInfo> Load(LedgerDb db, Guid id) =>
        (from u in db.Users join m in db.Members on u.Id equals m.UserId
         join f in db.Families on m.FamilyId equals f.Id where u.Id == id
         select new UserInfo(u.Id, u.Name, f.Id, f.Name, m.Role)).SingleAsync();
}
class ApiError(int status, string code, string message) : Exception(message)
{
    public int Status => status;
    public string Code => code;
    public static ApiError Bad(string message) => new(400, "invalid_input", message);
    public static ApiError Missing() => new(404, "not_found", "记录不存在或无权访问");
}
