using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

record RegisterBody(string Username, string Password, string Name, string? FamilyName = null, string? InviteCode = null);
record JoinBody(string InviteCode);
record InviteDto(Guid Id, string Code, DateTime ExpiresUtc);
record RevokedDto(bool Revoked);

static class Membership
{
    const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/auth/register", Register).AllowAnonymous()
            .WithSummary("注册并登录，填写邀请码则加入家庭，否则新建家庭")
            .WithDescription("用户名为 3–32 位英文字母、数字或下划线，密码 8–128 位，昵称 1–20 字。familyName 和 inviteCode 不能同时填写。");
        api.MapPost("/family/invitations", CreateInvite)
            .WithSummary("管理员生成 24 小时内一次有效的 8 位邀请码，替换旧码");
        api.MapGet("/family/invitations", ListInvites)
            .WithSummary("管理员查看当前有效邀请码，返回零或一条");
        api.MapDelete("/family/invitations/{id:guid}", Revoke)
            .WithSummary("管理员撤销本家庭指定邀请码");
        api.MapPost("/family/join", Join)
            .WithSummary("独立用户凭邀请码加入家庭，保留个人账本")
            .WithDescription("仅允许没有其他成员、共享交易和家庭预算的单人家庭管理员加入。原空家庭和旧邀请码失效。");
    }

    public static string Normalize(string? username) => username?.Trim().ToLowerInvariant() ?? "";

    public static async Task<LoginResult> SignIn(LedgerDb db, IMemoryCache cache, Guid userId)
    {
        var user = await Actor.Load(db, userId);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        cache.Set("login:" + token, userId, TimeSpan.FromHours(8));
        return new LoginResult(token, user);
    }

    static async Task<LoginResult> Register(RegisterBody body, LedgerDb db, IMemoryCache cache)
    {
        var username = Normalize(body.Username);
        var name = body.Name?.Trim() ?? "";
        var familyName = body.FamilyName?.Trim() ?? "";
        var joining = body.InviteCode != null;
        if (!Regex.IsMatch(username, @"\A[a-z0-9_]{3,32}\z"))
            throw ApiError.Bad("用户名须为 3–32 位英文字母、数字或下划线");
        if (name.Length is < 1 or > 20 || name.Any(char.IsControl))
            throw ApiError.Bad("请输入 1–20 字的昵称");
        if (string.IsNullOrWhiteSpace(body.Password) || body.Password.Length is < 8 or > 128)
            throw ApiError.Bad("密码须为 8–128 位，不能全为空格");
        if (familyName.Length > 24 || familyName.Any(char.IsControl) || (joining && familyName.Length > 0))
            throw ApiError.Bad("家庭名称限 24 字，请勿同时填写邀请码");

        var user = new User { Username = username, Name = name };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, body.Password);
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await db.Users.AnyAsync(u => u.Username == username))
            throw new ApiError(409, "username_taken", "用户名已被使用，请换一个或直接登录");

        Guid familyId;
        if (joining) familyId = await Redeem(db, body.InviteCode);
        else
        {
            var home = new Family { Name = familyName.Length > 0 ? familyName : name + "的家" };
            db.Families.Add(home);
            familyId = home.Id;
        }
        db.Users.Add(user);
        db.Accounts.Add(new Account { UserId = user.Id, Name = "日常账户" });
        db.Members.Add(new FamilyMember { UserId = user.Id, FamilyId = familyId, Role = joining ? "member" : "admin" });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await SignIn(db, cache, user.Id);
    }

    // A different request can move a solo user after authentication, before a write starts.
    public static async Task RequireCurrentFamily(LedgerDb db, Actor actor)
    {
        if (!await db.Members.AnyAsync(m => m.UserId == actor.Id && m.FamilyId == actor.FamilyId))
            throw FamilyChanged();
    }

    public static ApiError FamilyChanged() => new(409, "family_changed", "家庭已变更，请刷新后重试");

    static async Task RequireAdmin(LedgerDb db, Actor actor)
    {
        if (!await db.Members.AnyAsync(m => m.UserId == actor.Id && m.FamilyId == actor.FamilyId && m.Role == "admin"))
            throw new ApiError(403, "admin_only", "只有家庭管理员可以管理邀请码");
    }

    static InviteDto View(FamilyInvitation invite) =>
        new(invite.Id, invite.Code, DateTime.SpecifyKind(invite.ExpiresUtc, DateTimeKind.Utc));

    static async Task<InviteDto[]> ListInvites(LedgerDb db, Actor actor)
    {
        await RequireAdmin(db, actor);
        var now = DateTime.UtcNow;
        var invite = await db.Invitations.SingleOrDefaultAsync(i => i.FamilyId == actor.FamilyId && i.ExpiresUtc > now);
        return invite == null ? [] : [View(invite)];
    }

    static async Task<InviteDto> CreateInvite(LedgerDb db, Actor actor)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireAdmin(db, actor);
        string code;
        do { code = RandomNumberGenerator.GetString(Alphabet, 8); }
        while (await db.Invitations.AnyAsync(i => i.Code == code));
        await db.Invitations.Where(i => i.FamilyId == actor.FamilyId).ExecuteDeleteAsync();
        var invite = new FamilyInvitation { FamilyId = actor.FamilyId, Code = code, ExpiresUtc = DateTime.UtcNow.AddHours(24) };
        db.Invitations.Add(invite);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return View(invite);
    }

    static async Task<RevokedDto> Revoke(Guid id, LedgerDb db, Actor actor)
    {
        await RequireAdmin(db, actor);
        if (await db.Invitations.Where(i => i.Id == id && i.FamilyId == actor.FamilyId).ExecuteDeleteAsync() != 1)
            throw ApiError.Missing();
        return new(true);
    }

    // Both callers enlist redemption and the membership change in the same SQLite transaction.
    static async Task<Guid> Redeem(LedgerDb db, string? raw)
    {
        var code = raw?.Trim().ToUpperInvariant() ?? "";
        if (code.Length != 8 || code.Any(c => !Alphabet.Contains(c)))
            throw ApiError.Bad("请填写 8 位家庭邀请码");
        var invite = await db.Invitations.AsNoTracking().SingleOrDefaultAsync(i => i.Code == code);
        var now = DateTime.UtcNow;
        if (invite == null || await db.Invitations.Where(i => i.Id == invite.Id && i.ExpiresUtc > now)
                .ExecuteDeleteAsync() != 1)
            throw new ApiError(400, "invalid_invite", "邀请码无效、已使用或已过期，请向管理员索取新码");
        return invite.FamilyId;
    }

    static async Task<UserInfo> Join(JoinBody body, LedgerDb db, Actor actor)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var current = await db.Members.SingleAsync(m => m.UserId == actor.Id);
        var oldId = current.FamilyId;
        if (current.Role != "admin" || oldId != actor.FamilyId ||
            await db.Members.AnyAsync(m => m.FamilyId == oldId && m.UserId != actor.Id) ||
            await db.Transactions.AnyAsync(e => e.SharedFamilyId == oldId) ||
            await db.Budgets.AnyAsync(b => b.FamilyId == oldId))
            throw new ApiError(409, "family_in_use", "当前家庭已有其他成员、共享交易或家庭预算，无法切换家庭");
        var target = await Redeem(db, body.InviteCode);
        if (target == oldId) throw ApiError.Bad("不能使用自己家庭的邀请码");
        current.FamilyId = target;
        current.Role = "member";
        await db.SaveChangesAsync();
        await db.Families.Where(f => f.Id == oldId).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return await Actor.Load(db, actor.Id);
    }
}
