using Freight.Api.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Accounts;

public record OtpRequest(string Phone);
public record VerifyRequest(string Phone, string Code);
public record RefreshRequest(string RefreshToken);
public record UpdateMeRequest(string? DisplayName);

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static IEndpointRouteBuilder MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth").RequireRateLimiting(RateLimitPolicy).AllowAnonymous();

        auth.MapPost("/otp", async (OtpRequest req, IOtpService otp) =>
        {
            await otp.RequestAsync(req.Phone, OtpPurpose.SignIn);
            return Results.Accepted();
        });

        auth.MapPost("/verify", async (VerifyRequest req, IOtpService otp, UserManager<AppUser> users,
            ITokenService tokens, TimeProvider clock) =>
        {
            if (!await otp.VerifyAsync(req.Phone, req.Code, OtpPurpose.SignIn))
                throw new DomainException("otp_invalid", "That code is wrong or has expired.", StatusCodes.Status401Unauthorized);

            var e164 = PhoneNumber.NormalizeOrThrow(req.Phone);
            var user = await users.Users.SingleOrDefaultAsync(u => u.PhoneNumber == e164);
            var isNew = user is null;
            if (user is null)
            {
                user = new AppUser { UserName = e164, PhoneNumber = e164, PhoneNumberConfirmed = true, CreatedAt = clock.GetUtcNow() };
                var result = await users.CreateAsync(user);
                if (!result.Succeeded) throw new DomainException("signup_failed", string.Join("; ", result.Errors.Select(e => e.Description)));
            }
            if (user.AccessBlocked)
                throw new DomainException("user_locked_out", "This account is locked. Contact support.", StatusCodes.Status403Forbidden);

            return Results.Ok(await tokens.IssueAsync(user, isNew));
        });

        auth.MapPost("/refresh", async (RefreshRequest req, ITokenService tokens) => Results.Ok(await tokens.RefreshAsync(req.RefreshToken)));

        auth.MapPost("/logout", async (RefreshRequest req, ITokenService tokens) =>
        {
            await tokens.RevokeFamilyOfAsync(req.RefreshToken);
            return Results.NoContent();
        });

        app.MapGet("/me", async (ICurrentUser me, AppDbContext db) =>
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == me.UserId) ?? throw new NotFoundException();
            return Results.Ok(new { userId = user.Id, phone = user.PhoneNumber, displayName = user.DisplayName });
        }).RequireAuthorization();

        app.MapPatch("/me", async (UpdateMeRequest req, ICurrentUser me, AppDbContext db) =>
        {
            var name = req.DisplayName?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 100)
                throw new DomainException("display_name_invalid", "Enter a name up to 100 characters.", StatusCodes.Status422UnprocessableEntity);
            var user = await db.Users.SingleAsync(u => u.Id == me.UserId);
            user.DisplayName = name;
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        return app;
    }
}
