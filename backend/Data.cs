using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Username { get; set; }
    public required string Name { get; set; }
    public string PasswordHash { get; set; } = "";
}
public class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string Name { get; set; }
}
public class Category
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string Direction { get; set; }
}
public class Family
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
}
public class FamilyMember
{
    public Guid UserId { get; set; }
    public Guid FamilyId { get; set; }
    public required string Role { get; set; }
}
public class FamilyInvitation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FamilyId { get; set; }
    public required string Code { get; set; }
    public DateTime ExpiresUtc { get; set; }
}
public static class CategorySources
{
    public const string Rules = "rules";
    public const string DeepSeek = "deepseek";
    public const string Manual = "manual";
    public const string Uncategorized = "uncategorized";
    public const string Unknown = "unknown";
}
public class Entry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public DateOnly Date { get; set; }
    public required string Description { get; set; }
    public long AmountCents { get; set; }
    public required string Direction { get; set; }
    public Guid? CategoryId { get; set; }
    public string? OrderKey { get; set; }
    public string? CategorySource { get; set; }
    public Guid? SharedFamilyId { get; set; }
    public Guid? ImportBatchId { get; set; }
}
public class Budget
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? UserId { get; set; }
    public Guid? FamilyId { get; set; }
    public required string Month { get; set; }
    public long LimitCents { get; set; }
    public int ThresholdPercent { get; set; }
}
public class ImportBatch
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public required string RowsJson { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public bool Confirmed { get; set; }
    public string? ResultJson { get; set; }
}

public class LedgerDb(DbContextOptions<LedgerDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Family> Families => Set<Family>();
    public DbSet<FamilyMember> Members => Set<FamilyMember>();
    public DbSet<FamilyInvitation> Invitations => Set<FamilyInvitation>();
    public DbSet<Entry> Transactions => Set<Entry>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<ImportBatch> Imports => Set<ImportBatch>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<User>().HasIndex(x => x.Username).IsUnique();
        m.Entity<Account>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        var member = m.Entity<FamilyMember>();
        member.HasKey(x => x.UserId); // One family per user
        member.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        member.HasOne<Family>().WithMany().HasForeignKey(x => x.FamilyId);
        var invite = m.Entity<FamilyInvitation>();
        invite.HasOne<Family>().WithMany().HasForeignKey(x => x.FamilyId).OnDelete(DeleteBehavior.Cascade);
        invite.HasIndex(x => x.FamilyId).IsUnique();
        invite.HasIndex(x => x.Code).IsUnique();
        var entry = m.Entity<Entry>();
        entry.HasOne<Family>().WithMany().HasForeignKey(x => x.SharedFamilyId);
        entry.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        entry.HasOne<ImportBatch>().WithMany().HasForeignKey(x => x.ImportBatchId);
        entry.HasIndex(x => new { x.AccountId, x.Date });
        entry.HasIndex(x => new { x.SharedFamilyId, x.Date });
        entry.ToTable(t => t.HasCheckConstraint("ValidAmount", "AmountCents >= 0"));
        var budget = m.Entity<Budget>();
        budget.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        budget.HasOne<Family>().WithMany().HasForeignKey(x => x.FamilyId);
        budget.HasIndex(x => new { x.FamilyId, x.Month }).IsUnique();
        budget.HasIndex(x => new { x.UserId, x.Month }).IsUnique();
        budget.ToTable(t => t.HasCheckConstraint("OneOwner", "(UserId IS NULL) <> (FamilyId IS NULL)"));
    }

    // EnsureCreated does not alter existing SQLite tables. Keep old rows and pending batches.
    void UpgradeSchema()
    {
        using var tx = Database.BeginTransaction();
        if (!Database.SqlQueryRaw<int>(
                "SELECT 1 AS Value FROM pragma_table_info('Transactions') WHERE name = 'OrderKey' COLLATE NOCASE").Any())
            Database.ExecuteSqlRaw("ALTER TABLE Transactions ADD COLUMN OrderKey TEXT NULL");
        if (!Database.SqlQueryRaw<int>(
                "SELECT 1 AS Value FROM pragma_table_info('Transactions') WHERE name = 'CategorySource' COLLATE NOCASE").Any())
            Database.ExecuteSqlRaw("ALTER TABLE Transactions ADD COLUMN CategorySource TEXT NULL");
        if (!Database.SqlQueryRaw<int>(
                "SELECT 1 AS Value FROM pragma_table_info('Imports') WHERE name = 'ResultJson' COLLATE NOCASE").Any())
            Database.ExecuteSqlRaw("ALTER TABLE Imports ADD COLUMN ResultJson TEXT NULL");
        Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS Invitations (
                Id TEXT NOT NULL PRIMARY KEY,
                FamilyId TEXT NOT NULL REFERENCES Families(Id) ON DELETE CASCADE,
                Code TEXT NOT NULL,
                ExpiresUtc TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Invitations_FamilyId ON Invitations(FamilyId);
            CREATE UNIQUE INDEX IF NOT EXISTS IX_Invitations_Code ON Invitations(Code);
            """);
        tx.Commit();
    }

    public void Initialize()
    {
        if (!Database.EnsureCreated()) UpgradeSchema();
        if (Users.Any()) return;
        var home = new Family { Name = "演示家庭" };
        Families.Add(home);
        var categories = new[] { "餐饮", "交通", "购物", "居住", "娱乐", "医疗", "工资", "其他收入" }
            .ToDictionary(name => name, name => new Category {
                Name = name, Direction = name is "工资" or "其他收入" ? "income" : "expense"
            });
        Categories.AddRange(categories.Values);
        Account AddMember(string username, string name, string role)
        {
            var user = new User { Username = username, Name = name };
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, "Demo123!");
            Users.Add(user);
            Members.Add(new FamilyMember { UserId = user.Id, FamilyId = home.Id, Role = role });
            var account = new Account { UserId = user.Id, Name = "日常账户" };
            Accounts.Add(account);
            return account;
        }
        var admin = AddMember("admin", "小林", "admin");
        var member = AddMember("member", "小陈", "member");
        void Add(Account owner, int day, string description, long cents, string category, bool shared)
        {
            var cat = categories[category];
            Transactions.Add(new Entry {
                AccountId = owner.Id, Date = new(2026, 12, day), Description = description,
                AmountCents = cents, CategoryId = cat.Id, Direction = cat.Direction,
                SharedFamilyId = shared ? home.Id : null
            });
        }
        Add(admin, 1, "工资到账", 600000, "工资", false);
        Add(admin, 3, "食堂午饭", 1800, "餐饮", false);
        Add(admin, 6, "家庭聚餐", 12000, "餐饮", true);
        Add(member, 8, "个人地铁", 500, "交通", false);
        Add(member, 9, "家庭超市", 6800, "购物", true);
        Budgets.Add(new Budget { FamilyId = home.Id, Month = "2026-12", LimitCents = 20000, ThresholdPercent = 80 });
        SaveChanges();
    }
}
