using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Admin;

public record ReasonRequest(string? Reason);

/// <summary>Staff endpoints for the verification queue and users. All under /admin, Staff policy; every change is audited.</summary>
public static class AdminVerificationEndpoints
{
    public static RouteGroupBuilder MapAdminVerification(this RouteGroupBuilder admin)
    {
        admin.MapGet("/ping", () => Results.Ok("pong"));

        admin.MapGet("/verification/queue", async (string? type, int? page, int? pageSize, AppDbContext db) =>
        {
            var docs = db.Documents.AsNoTracking().Where(d => d.Status == DocStatus.Pending);
            if (Enum.TryParse<DocumentType>(type, true, out var t)) docs = docs.Where(d => d.Type == t);
            var size = Math.Clamp(pageSize ?? Paging.MaxSize, 1, Paging.MaxSize);
            var skip = (Math.Max(page ?? 1, 1) - 1) * size;
            var documentsTotal = await docs.CountAsync();
            var payoutAccountsTotal = await db.PayoutAccounts.CountAsync(a => a.Status == DocStatus.Pending);
            var documents = await (from d in docs
                                   join u in db.Users on d.OwnerUserId equals u.Id
                                   join c in db.Carriers on d.CarrierId equals c.Id into cs
                                   from c in cs.DefaultIfEmpty()
                                   join tr in db.Trucks on d.TruckId equals tr.Id into ts
                                   from tr in ts.DefaultIfEmpty()
                                   orderby d.CreatedAt
                                   select new
                                   {
                                       d.Id, type = d.Type.ToString(), d.OwnerUserId, ownerPhone = u.PhoneNumber, ownerName = u.DisplayName,
                                       carrierName = c == null ? null : c.Name, truckPlate = tr == null ? null : tr.PlateNumber, d.ExpiresOn, d.CreatedAt,
                                   }).Skip(skip).Take(size).ToListAsync();
            var payoutAccounts = await (from a in db.PayoutAccounts.AsNoTracking()
                                        join c in db.Carriers on a.CarrierId equals c.Id
                                        join u in db.Users on c.OwnerUserId equals u.Id
                                        where a.Status == DocStatus.Pending
                                        orderby a.CreatedAt
                                        select new
                                        {
                                            a.Id, carrierName = c.Name, ownerName = u.DisplayName, ownerPhone = u.PhoneNumber,
                                            kind = a.Kind.ToString(), a.BankCode, a.AccountNumber, a.AccountName, a.CreatedAt,
                                        }).Skip(skip).Take(size).ToListAsync();
            return Results.Ok(new { documents, payoutAccounts, documentsTotal, payoutAccountsTotal });
        });

        admin.MapGet("/documents/{id:guid}/file", async (Guid id, HttpContext http, ICurrentUser me, IVerificationService verification) =>
        {
            var url = await verification.GetDocumentUrlAsync(id, me.UserId, asStaff: true);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { url });
        });

        admin.MapPost("/documents/{id:guid}/approve", async (Guid id, ICurrentUser me, IVerificationService verification) =>
        {
            await verification.ReviewDocumentAsync(id, true, null, me.UserId);
            return Results.NoContent();
        });

        admin.MapPost("/documents/{id:guid}/reject", async (Guid id, ReasonRequest req, ICurrentUser me, IVerificationService verification) =>
        {
            await verification.ReviewDocumentAsync(id, false, req.Reason, me.UserId);
            return Results.NoContent();
        });

        admin.MapPost("/payout-accounts/{id:guid}/approve", async (Guid id, ICurrentUser me, IVerificationService verification) =>
        {
            await verification.ReviewPayoutAccountAsync(id, true, null, me.UserId);
            return Results.NoContent();
        });

        admin.MapPost("/payout-accounts/{id:guid}/reject", async (Guid id, ReasonRequest req, ICurrentUser me, IVerificationService verification) =>
        {
            await verification.ReviewPayoutAccountAsync(id, false, req.Reason, me.UserId);
            return Results.NoContent();
        });

        admin.MapGet("/users", async (string? query, int? page, int? pageSize, HttpContext http, AppDbContext db) =>
        {
            var q = (query ?? "").Trim();
            var users = db.Users.AsNoTracking();
            if (q.Length > 0)
                users = users.Where(u => (u.PhoneNumber != null && u.PhoneNumber.Contains(q)) || (u.DisplayName != null && u.DisplayName.Contains(q))
                                         || (u.Email != null && u.Email.Contains(q)));
            return Results.Ok(await (from u in users
                                     join m in db.CarrierMembers on u.Id equals m.UserId into ms
                                     from m in ms.DefaultIfEmpty()
                                     join c in db.Carriers on m.CarrierId equals c.Id into cs
                                     from c in cs.DefaultIfEmpty()
                                     orderby u.CreatedAt descending
                                     select new
                                     {
                                         u.Id, phone = u.PhoneNumber, u.Email, u.DisplayName, u.IsSuspended, u.AccessBlocked, u.CreatedAt,
                                         carrierName = c == null ? null : c.Name, isOwner = m != null && m.IsOwner, isDriver = m != null && m.IsDriver,
                                     }).PageAsync(http, page, pageSize));
        });

        return admin;
    }
}
