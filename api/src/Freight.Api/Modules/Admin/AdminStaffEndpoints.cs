using Freight.Api.Modules.Accounts;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Admin;

public record CreateStaffRequest(string Email, string Name, string Role);
public record ChangeRoleRequest(string Role);

/// <summary>Admins manage staff accounts: add (with a one-time setup link), change role, disable/enable, reset 2FA.</summary>
public static class AdminStaffEndpoints
{
    public static RouteGroupBuilder MapAdminStaff(this RouteGroupBuilder admin)
    {
        var g = admin.MapGroup("/staff").RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        g.MapGet("/", async (AppDbContext db) =>
        {
            var staff = await (from u in db.Users.AsNoTracking()
                               join ur in db.UserRoles on u.Id equals ur.UserId
                               join r in db.Roles on ur.RoleId equals r.Id
                               where r.Name == Roles.Admin || r.Name == Roles.Support
                               orderby u.DisplayName
                               select new { u.Id, u.Email, u.DisplayName, role = r.Name, u.AccessBlocked, u.TwoFactorEnabled, u.LastSignInAt })
                .ToListAsync();
            return Results.Ok(staff.Select(s => new
            {
                s.Id, s.Email, name = s.DisplayName ?? s.Email, s.role,
                status = s.AccessBlocked ? "Disabled" : !s.TwoFactorEnabled ? "SetupPending" : "Active",
                s.LastSignInAt,
            }));
        });

        g.MapPost("/", async (CreateStaffRequest req, ICurrentUser me, UserManager<AppUser> users, AppDbContext db, IConfiguration config,
            TimeProvider clock, IAuditLog audit) =>
        {
            var role = CheckRole(req.Role);
            var email = (req.Email ?? "").Trim();
            if (!email.Contains('@') || string.IsNullOrWhiteSpace(req.Name))
                throw new DomainException("staff_invalid", "Enter a name and an email address.", StatusCodes.Status422UnprocessableEntity);
            if (await users.FindByEmailAsync(email) is not null)
                throw new DomainException("email_taken", "A staff account with that email already exists.");
            var user = new AppUser { UserName = email, Email = email, DisplayName = req.Name.Trim(), CreatedAt = clock.GetUtcNow() };
            Check(await users.CreateAsync(user));
            Check(await users.AddToRoleAsync(user, role));
            var url = await NewSetupLinkAsync(db, config, user.Id, clock.GetUtcNow());
            await audit.RecordAsync(me.UserId, "staff.create", "User", user.Id, new { email, role });
            return Results.Created($"/admin/staff/{user.Id}", new { id = user.Id, setupUrl = url });
        });

        g.MapPatch("/{id:guid}", async (Guid id, ChangeRoleRequest req, ICurrentUser me, UserManager<AppUser> users, AppDbContext db, IAuditLog audit) =>
        {
            var role = CheckRole(req.Role);
            NotSelf(id, me);
            var user = await StaffAsync(users, id);
            var current = (await users.GetRolesAsync(user)).Where(r => r is Roles.Admin or Roles.Support).ToList();
            if (current.SequenceEqual([role])) return Results.NoContent();
            if (current.Contains(Roles.Admin)) await EnsureAnotherAdminAsync(db, id);
            Check(await users.RemoveFromRolesAsync(user, current));
            Check(await users.AddToRoleAsync(user, role));
            await audit.RecordAsync(me.UserId, "staff.role", "User", id, new { from = current, to = role });
            return Results.NoContent();
        });

        g.MapPost("/{id:guid}/disable", async (Guid id, ICurrentUser me, UserManager<AppUser> users, AppDbContext db, ITokenService tokens, IAuditLog audit) =>
        {
            NotSelf(id, me);
            var user = await StaffAsync(users, id);
            if (await users.IsInRoleAsync(user, Roles.Admin)) await EnsureAnotherAdminAsync(db, id);
            user.AccessBlocked = true;
            Check(await users.UpdateAsync(user));
            await tokens.RevokeAllForUserAsync(id);
            await audit.RecordAsync(me.UserId, "staff.disable", "User", id);
            return Results.NoContent();
        });

        g.MapPost("/{id:guid}/enable", async (Guid id, ICurrentUser me, UserManager<AppUser> users, IAuditLog audit) =>
        {
            var user = await StaffAsync(users, id);
            user.AccessBlocked = false;
            Check(await users.UpdateAsync(user));
            await audit.RecordAsync(me.UserId, "staff.enable", "User", id);
            return Results.NoContent();
        });

        g.MapPost("/{id:guid}/reset-2fa", async (Guid id, ICurrentUser me, UserManager<AppUser> users, AppDbContext db, IConfiguration config,
            TimeProvider clock, ITokenService tokens, IAuditLog audit) =>
        {
            NotSelf(id, me);
            var user = await StaffAsync(users, id);
            Check(await users.SetTwoFactorEnabledAsync(user, false));
            Check(await users.ResetAuthenticatorKeyAsync(user));
            // A phished or stolen password must not be able to enrol a new authenticator before the owner does.
            if (await users.HasPasswordAsync(user)) Check(await users.RemovePasswordAsync(user));
            await tokens.RevokeAllForUserAsync(id);
            var url = await NewSetupLinkAsync(db, config, id, clock.GetUtcNow());
            await audit.RecordAsync(me.UserId, "staff.reset_2fa", "User", id);
            return Results.Ok(new { setupUrl = url });
        });

        return admin;
    }

    private static string CheckRole(string? role) => role switch
    {
        Roles.Admin => Roles.Admin,
        Roles.Support => Roles.Support,
        _ => throw new DomainException("role_invalid", "Role must be Admin or Support.", StatusCodes.Status422UnprocessableEntity),
    };

    private static void NotSelf(Guid id, ICurrentUser me)
    {
        if (id == me.UserId)
            throw new DomainException("cannot_change_self", "Ask another Admin to change your own account.", StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<AppUser> StaffAsync(UserManager<AppUser> users, Guid id)
    {
        var user = await users.FindByIdAsync(id.ToString()) ?? throw new NotFoundException();
        if (!(await users.IsInRoleAsync(user, Roles.Admin) || await users.IsInRoleAsync(user, Roles.Support))) throw new NotFoundException();
        return user;
    }

    /// <summary>Backstop: there must always be another active Admin besides the one being demoted or disabled.</summary>
    private static async Task EnsureAnotherAdminAsync(AppDbContext db, Guid exceptUserId)
    {
        var others = await (from u in db.Users
                            join ur in db.UserRoles on u.Id equals ur.UserId
                            join r in db.Roles on ur.RoleId equals r.Id
                            where r.Name == Roles.Admin && u.Id != exceptUserId && !u.AccessBlocked
                            select u.Id).AnyAsync();
        if (!others) throw new DomainException("last_admin", "There must be at least one active Admin.", StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<string> NewSetupLinkAsync(AppDbContext db, IConfiguration config, Guid userId, DateTimeOffset now)
    {
        await db.StaffSetupTokens.Where(t => t.UserId == userId && t.UsedAt == null).ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now));
        var (row, token) = StaffSetupToken.Create(userId, now);
        db.StaffSetupTokens.Add(row);
        await db.SaveChangesAsync();
        var origin = (config["Admin:Origin"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        // The token travels in the fragment, so it never reaches a server log.
        return $"{origin.TrimEnd('/')}/setup#{token}";
    }

    private static void Check(IdentityResult r)
    {
        if (!r.Succeeded) throw new DomainException("staff_invalid", string.Join("; ", r.Errors.Select(e => e.Description)), StatusCodes.Status422UnprocessableEntity);
    }
}
