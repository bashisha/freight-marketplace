using Freight.Api.Modules.Accounts;

namespace Freight.Api.Shared;

/// <summary>
/// A staff action lost the race (or came late): someone else already handled the item. 409 with code
/// <c>already_handled</c> and <c>details.handledBy</c> / <c>details.handledAt</c> so the admin app can say who.
/// </summary>
public class AlreadyHandledException : DomainException
{
    public AlreadyHandledException(string handledBy, DateTimeOffset? handledAt)
        : base("already_handled", $"Already handled by {handledBy}.", StatusCodes.Status409Conflict)
    {
        Details = new { handledBy, handledAt };
    }

    /// <summary>Names the staff member who handled it, or <paramref name="fallback"/> when it wasn't a person.</summary>
    public static async Task<AlreadyHandledException> ByAsync(AppDbContext db, Guid? userId, DateTimeOffset? at, string fallback = "another staff member") =>
        new(userId is { } id ? await new StaffDirectory(db).NameOfAsync(id) : fallback, at);
}
