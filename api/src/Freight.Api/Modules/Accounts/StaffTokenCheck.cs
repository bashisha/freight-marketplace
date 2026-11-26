using System.Security.Claims;
using Freight.Api.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Accounts;

/// <summary>
/// Staff tokens are re-checked against the database on every request: a disabled account is refused at once and a
/// role change applies to the next request, rather than when the 15-minute access token expires.
/// </summary>
public static class StaffTokenCheck
{
    public static async Task ValidateAsync(TokenValidatedContext ctx)
    {
        if (ctx.Principal?.Identity is not ClaimsIdentity identity) return;
        var roleClaims = identity.FindAll("role").ToList();
        if (!roleClaims.Any(c => c.Value is Roles.Admin or Roles.Support)) return;
        if (!Guid.TryParse(identity.FindFirst("sub")?.Value, out var userId))
        {
            ctx.Fail("staff_invalid");
            return;
        }

        var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var blocked = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (bool?)u.AccessBlocked).SingleOrDefaultAsync();
        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == userId select r.Name).ToListAsync();
        if (blocked is null or true || !roles.Any(r => r is Roles.Admin or Roles.Support))
        {
            ctx.Fail("staff_access_revoked");
            return;
        }
        foreach (var c in roleClaims) identity.RemoveClaim(c);
        foreach (var r in roles) identity.AddClaim(new Claim("role", r!));
    }

    /// <summary>Tells the admin app the account was disabled (not just an expired token), so it can say so.</summary>
    public static async Task ChallengeAsync(JwtBearerChallengeContext ctx)
    {
        if (ctx.AuthenticateFailure?.Message != "staff_access_revoked") return;
        ctx.HandleResponse();
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await ctx.Response.WriteAsJsonAsync(new { status = 401, code = "staff_access_revoked", title = "Your staff account was disabled." },
            options: null, contentType: "application/problem+json");
    }
}
