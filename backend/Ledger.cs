using System.Globalization;
using Microsoft.EntityFrameworkCore;

record EntryDto(Guid Id, Guid AccountId, Guid OwnerId, DateOnly Date, string Description, long AmountCents,
    string Direction, Guid? CategoryId, string Visibility, string CategorySource);
record TransactionsDto(List<EntryDto> Rows);
record ChangeCategory(Guid? CategoryId);
record ChangeVisibility(string Visibility);
record SetBudget(long LimitCents, int ThresholdPercent);
record BudgetDto(string Month, string Scope, long? LimitCents, long UsedCents, long? RemainingCents,
    int ThresholdPercent, bool Warning);
record Breakdown(Guid? CategoryId, string Name, long AmountCents);
record Summary(string Month, string Scope, long IncomeCents, long ExpenseCents, long BalanceCents,
    List<Breakdown> CategoryBreakdown);

static class Ledger
{
    public const long MaxCents = 99_999_999_999L;
    public static bool ValidMonth(string? month) => DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year < 9999;

    // Every read starts with the same scope, including budgets and chat.
    static IQueryable<Entry> Visible(LedgerDb db, Actor actor, string month, string scope)
    {
        if (!ValidMonth(month)) throw ApiError.Bad("月份应为 YYYY-MM");
        var start = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var end = start.AddMonths(1);
        var entries = db.Transactions.AsNoTracking().Where(x => x.Date >= start && x.Date < end);
        return scope switch {
            "personal" => entries.Where(x => x.Account.UserId == actor.Id),
            "family" => entries.Where(x => x.SharedFamilyId == actor.FamilyId),
            _ => throw ApiError.Bad("scope 仅支持 personal 或 family")
        };
    }

    public static async Task<Summary> Report(LedgerDb db, Actor actor, string month, string scope)
    {
        var sums = await Visible(db, actor, month, scope).GroupBy(x => new { x.Direction, x.CategoryId })
            .Select(g => new { g.Key.Direction, g.Key.CategoryId, Amount = g.Sum(x => x.AmountCents) }).ToListAsync();
        var names = await db.Categories.ToDictionaryAsync(c => c.Id, c => c.Name);
        var income = sums.Where(x => x.Direction == "income").Sum(x => x.Amount);
        var expenses = sums.Where(x => x.Direction == "expense").OrderByDescending(x => x.Amount)
            .Select(x => new Breakdown(x.CategoryId, x.CategoryId is Guid id ? names[id] : "待分类", x.Amount)).ToList();
        var spent = expenses.Sum(x => x.AmountCents);
        return new(month, scope, income, spent, income - spent, expenses);
    }

    static async Task<BudgetDto> BudgetFor(LedgerDb db, Actor actor, string month, string scope, SetBudget? body)
    {
        var used = await Visible(db, actor, month, scope).Where(x => x.Direction == "expense").SumAsync(x => x.AmountCents);
        var family = scope == "family";
        if (body != null && family && actor.Current.Role != "admin")
            throw new ApiError(403, "admin_only", "仅管理员可修改家庭预算");
        Guid? userId = family ? null : actor.Id;
        Guid? familyId = family ? actor.FamilyId : null;
        var budget = await db.Budgets.SingleOrDefaultAsync(x =>
            x.Month == month && x.UserId == userId && x.FamilyId == familyId);
        if (body != null)
        {
            if (body.LimitCents is <= 0 or > MaxCents || body.ThresholdPercent is < 1 or > 100)
                throw ApiError.Bad("预算金额须为正整数分且不超过 99999999999，预警比例为 1 至 100");
            if (budget == null)
            {
                budget = new Budget { Month = month, UserId = userId, FamilyId = familyId };
                db.Budgets.Add(budget);
            }
            budget.LimitCents = body.LimitCents;
            budget.ThresholdPercent = body.ThresholdPercent;
            await db.SaveChangesAsync();
        }
        return new(month, scope, budget?.LimitCents, used, budget?.LimitCents - used,
            budget?.ThresholdPercent ?? 80, budget != null && used * 100m >= budget.LimitCents * budget.ThresholdPercent);
    }

    static async Task<Entry> FindOwned(LedgerDb db, Actor actor, Guid id) =>
        await db.Transactions.Include(x => x.Account).SingleOrDefaultAsync(x => x.Id == id && x.Account.UserId == actor.Id)
        ?? throw ApiError.Missing();

    static EntryDto View(Entry e) => new(e.Id, e.AccountId, e.Account.UserId, e.Date, e.Description,
        e.AmountCents, e.Direction, e.CategoryId, e.SharedFamilyId == null ? "private" : "family",
        e.CategoryId == null ? CategorySources.Uncategorized : e.CategorySource ?? CategorySources.Unknown);

    internal static async Task<EntryDto> UpdateCategory(LedgerDb db, Actor actor, Guid id, ChangeCategory body)
    {
        var entry = await FindOwned(db, actor, id);
        if (body.CategoryId != null && !await db.Categories.AnyAsync(x => x.Id == body.CategoryId && x.Direction == entry.Direction))
            throw ApiError.Bad("类别不存在或收支方向不匹配");
        entry.CategoryId = body.CategoryId;
        entry.CategorySource = body.CategoryId == null ? CategorySources.Uncategorized : CategorySources.Manual;
        await db.SaveChangesAsync();
        return View(entry);
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/transactions", async (LedgerDb db, Actor actor, string month, Guid? categoryId, string scope = "personal") => {
            var entries = Visible(db, actor, month, scope);
            if (categoryId.HasValue) entries = entries.Where(x => x.CategoryId == categoryId);
            var rows = await entries.Include(x => x.Account).OrderByDescending(x => x.Date).ThenBy(x => x.Id).ToListAsync();
            return new TransactionsDto(rows.Select(View).ToList());
        }).WithSummary("查询月度账单，可按类别筛选");
        api.MapPatch("/transactions/{id:guid}/category", UpdateCategory)
            .WithTags("SmartLedger.Api")
            .WithSummary("修正本人的交易类别，传 null 恢复待分类");
        api.MapPatch("/transactions/{id:guid}/visibility", async (LedgerDb db, Actor actor, Guid id, ChangeVisibility body) => {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (body.Visibility == "family") await Membership.RequireCurrentFamily(db, actor);
            var entry = await FindOwned(db, actor, id);
            entry.SharedFamilyId = body.Visibility switch {
                "private" => null, "family" => actor.FamilyId,
                _ => throw ApiError.Bad("visibility 仅支持 private 或 family")
            };
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return View(entry);
        }).WithSummary("设置本人交易的家庭可见性");
        api.MapGet("/reports/summary", (LedgerDb db, Actor actor, string month, string scope = "personal") =>
            Report(db, actor, month, scope)).WithSummary("月度收支、结余与支出分类");
        api.MapGet("/budgets", (LedgerDb db, Actor actor, string month, string scope = "personal") =>
            BudgetFor(db, actor, month, scope, null)).WithSummary("预算用量与预警，未设置时限额为 null");
        api.MapPut("/budgets/{scope}/{month}", async (LedgerDb db, Actor actor, string scope, string month, SetBudget body) => {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (scope == "family") await Membership.RequireCurrentFamily(db, actor);
            var result = await BudgetFor(db, actor, month, scope, body);
            await tx.CommitAsync();
            return result;
        }).WithSummary("设置月度总预算，家庭预算限管理员修改");
    }
}
