using Freight.Api.Shared.Audit;
using System.Security.Cryptography;
using Freight.Api.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Accounts;

public record StaffCredentials(string Email, string Password);
public record StaffLoginRequest(string Email, string Password, string TotpCode);
public record StaffSetupRequest(string Token, string Password);
public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public static class StaffAuthEndpoints
{
    public const string StaffPolicy = "Staff";
    public const string AdminPolicy = "Admin";

    public static IEndpointRouteBuilder MapStaffAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/staff/auth").RequireRateLimiting(AuthEndpoints.RateLimitPolicy).AllowAnonymous();

        g.MapPost("/setup", async (StaffSetupRequest req, UserManager<AppUser> users, AppDbContext db, TimeProvider clock) =>
        {
            var now = clock.GetUtcNow();
            var hash = StaffSetupToken.Hash(req.Token ?? "");
            var row = await db.StaffSetupTokens.SingleOrDefaultAsync(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
                ?? throw new DomainException("setup_link_invalid", "This setup link has expired or was already used. Ask an Admin for a new one.", StatusCodes.Status400BadRequest);
            var user = await users.FindByIdAsync(row.UserId.ToString()) ?? throw new DomainException("setup_link_invalid", "This setup link is no longer valid.", StatusCodes.Status400BadRequest);
            if (user.AccessBlocked) throw new DomainException("setup_link_invalid", "This staff account is disabled.", StatusCodes.Status400BadRequest);
            if (await users.HasPasswordAsync(user)) Check(await users.RemovePasswordAsync(user));
            Check(await users.AddPasswordAsync(user, req.Password ?? ""));
            user.EmailConfirmed = true;
            Check(await users.UpdateAsync(user));
            row.UsedAt = now;
            await db.SaveChangesAsync();
            return Results.Ok(new { email = user.Email });
        });

        g.MapPost("/totp/setup", async (StaffCredentials req, UserManager<AppUser> users) =>
        {
            var user = await CheckPasswordAsync(users, req.Email, req.Password);
            if (user.TwoFactorEnabled)
                throw new DomainException("totp_already_enabled", "Two-step sign-in is already set up. Ask an admin to reset it.");
            await users.ResetAuthenticatorKeyAsync(user);
            var key = (await users.GetAuthenticatorKeyAsync(user))!;
            var uri = $"otpauth://totp/Freight:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer=Freight&digits=6";
            return Results.Ok(new { setupKey = key, otpAuthUri = uri });
        });

        g.MapPost("/totp/confirm", async (StaffLoginRequest req, UserManager<AppUser> users, TimeProvider clock) =>
        {
            var user = await CheckPasswordAsync(users, req.Email, req.Password);
            var key = await users.GetAuthenticatorKeyAsync(user);
            if (key is null || !TotpValidator.IsValid(key, req.TotpCode, clock.GetUtcNow())) throw await WrongCodeAsync(users, user);
            await users.ResetAccessFailedCountAsync(user);
            await users.SetTwoFactorEnabledAsync(user, true);
            return Results.NoContent();
        });

        g.MapPost("/login", async (StaffLoginRequest req, UserManager<AppUser> users, ITokenService tokens, TimeProvider clock) =>
        {
            var user = await CheckPasswordAsync(users, req.Email, req.Password);
            if (!user.TwoFactorEnabled)
                throw new DomainException("totp_setup_required", "Set up two-step sign-in first.", StatusCodes.Status403Forbidden)
                    { Details = new { requiresTotpSetup = true } };
            var key = await users.GetAuthenticatorKeyAsync(user);
            if (key is null || !TotpValidator.IsValid(key, req.TotpCode, clock.GetUtcNow())) throw await WrongCodeAsync(users, user);
            await users.ResetAccessFailedCountAsync(user);
            user.LastSignInAt = clock.GetUtcNow();
            await users.UpdateAsync(user);
            return Results.Ok(await tokens.IssueAsync(user));
        });

        var staff = app.MapGroup("/staff").RequireAuthorization(StaffPolicy);
        staff.MapGet("/me", async (ICurrentUser me, UserManager<AppUser> users) =>
        {
            var user = await users.FindByIdAsync(me.UserId.ToString()) ?? throw new NotFoundException();
            var roles = await users.GetRolesAsync(user);
            return Results.Ok(new { user.Id, user.Email, name = user.DisplayName ?? user.Email, role = roles.Contains(Roles.Admin) ? Roles.Admin : Roles.Support });
        });
        staff.MapPost("/auth/password", async (ChangePasswordRequest req, ICurrentUser me, UserManager<AppUser> users, IAuditLog audit) =>
        {
            var user = await users.FindByIdAsync(me.UserId.ToString()) ?? throw new NotFoundException();
            var result = await users.ChangePasswordAsync(user, req.CurrentPassword ?? "", req.NewPassword ?? "");
            if (!result.Succeeded)
                throw new DomainException("password_invalid", string.Join(" ", result.Errors.Select(e => e.Description)), StatusCodes.Status422UnprocessableEntity);
            await audit.RecordAsync(me.UserId, "staff.password", "User", me.UserId);
            return Results.NoContent();
        });

        return app;
    }

    /// <summary>Checks the password for a staff account; failures count towards Identity lockout.</summary>
    private static async Task<AppUser> CheckPasswordAsync(UserManager<AppUser> users, string email, string password)
    {
        var invalid = new DomainException("login_invalid", "Email or password is wrong.", StatusCodes.Status401Unauthorized);
        var user = await users.FindByEmailAsync(email ?? "");
        if (user is null || user.AccessBlocked) throw invalid;
        if (!(await users.IsInRoleAsync(user, Roles.Admin) || await users.IsInRoleAsync(user, Roles.Support))) throw invalid;
        if (await users.IsLockedOutAsync(user))
            throw new DomainException("login_locked", "Too many attempts. Try again later.", StatusCodes.Status423Locked);
        if (!await users.CheckPasswordAsync(user, password ?? ""))
        {
            await users.AccessFailedAsync(user);
            throw invalid;
        }
        return user;
    }

    /// <summary>A wrong authenticator code counts towards the same lock-out as a wrong password (5 -> 15 minutes).</summary>
    private static async Task<DomainException> WrongCodeAsync(UserManager<AppUser> users, AppUser user)
    {
        await users.AccessFailedAsync(user);
        return new DomainException("totp_invalid", "That code is wrong.", StatusCodes.Status401Unauthorized);
    }

    private static void Check(IdentityResult r)
    {
        if (!r.Succeeded)
            throw new DomainException("password_invalid", string.Join(" ", r.Errors.Select(e => e.Description)), StatusCodes.Status422UnprocessableEntity);
    }
}

/// <summary>RFC 6238 TOTP check (SHA1, 6 digits, 30 s steps, ±1 step drift) against the injected clock.</summary>
public static class TotpValidator
{
    public static bool IsValid(string base32Key, string? code, DateTimeOffset now)
    {
        if (code is null || code.Trim().Length != 6) return false;
        var key = Base32Decode(base32Key);
        var step = now.ToUnixTimeSeconds() / 30;
        for (var drift = -1; drift <= 1; drift++)
            if (CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(Compute(key, step + drift)),
                    System.Text.Encoding.ASCII.GetBytes(code.Trim())))
                return true;
        return false;
    }

    private static string Compute(byte[] key, long counter)
    {
        var msg = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(msg);
        var hash = HMACSHA1.HashData(key, msg);
        var o = hash[^1] & 0xf;
        var bin = ((hash[o] & 0x7f) << 24) | (hash[o + 1] << 16) | (hash[o + 2] << 8) | hash[o + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    private static byte[] Base32Decode(string s)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in s.TrimEnd('=').ToUpperInvariant())
        {
            var v = alphabet.IndexOf(c);
            if (v < 0) continue;
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return bytes.ToArray();
    }
}

public class RoleSeedConfig : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public static readonly Guid AdminRoleId = Guid.Parse("6f1d5d6a-0000-4000-8000-000000000001");
    public static readonly Guid SupportRoleId = Guid.Parse("6f1d5d6a-0000-4000-8000-000000000002");

    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> b) => b.HasData(
        new IdentityRole<Guid> { Id = AdminRoleId, Name = Roles.Admin, NormalizedName = "ADMIN", ConcurrencyStamp = "admin" },
        new IdentityRole<Guid> { Id = SupportRoleId, Name = Roles.Support, NormalizedName = "SUPPORT", ConcurrencyStamp = "support" });
}

/// <summary>`dotnet run -- seed-admin --email someone@example.com` creates the first admin and prints a one-time password.</summary>
public static class SeedAdminCommand
{
    public static async Task<bool> TryRunAsync(WebApplication app, string[] args)
    {
        if (args.Length == 0 || args[0] != "seed-admin") return false;
        var emailIdx = Array.IndexOf(args, "--email");
        if (emailIdx < 0 || emailIdx + 1 >= args.Length)
        {
            Console.Error.WriteLine("usage: seed-admin --email <email>");
            Environment.ExitCode = 2;
            return true;
        }
        var email = args[emailIdx + 1];
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var password = GeneratePassword();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            Console.Error.WriteLine(string.Join("; ", created.Errors.Select(e => e.Description)));
            Environment.ExitCode = 1;
            return true;
        }
        await users.AddToRoleAsync(user, Roles.Admin);
        Console.WriteLine($"Admin {email} created. One-time password: {password}");
        Console.WriteLine("Sign in to the admin panel and set up two-step sign-in, then change this password.");
        return true;
    }

    /// <summary>
    /// A random one-time password that always satisfies the Identity password rules (upper, lower, digit, symbol, 12+).
    /// Plain Base64 sometimes has no symbol and was rejected at random.
    /// </summary>
    public static string GeneratePassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnpqrstuvwxyz", digits = "23456789", symbols = "!@#$%*-_=+?";
        const string all = upper + lower + digits + symbols;
        var chars = new List<char>
        {
            upper[RandomNumberGenerator.GetInt32(upper.Length)], lower[RandomNumberGenerator.GetInt32(lower.Length)],
            digits[RandomNumberGenerator.GetInt32(digits.Length)], symbols[RandomNumberGenerator.GetInt32(symbols.Length)],
        };
        while (chars.Count < 20) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        // Shuffle so the required characters aren't always first.
        for (var i = chars.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }
}
