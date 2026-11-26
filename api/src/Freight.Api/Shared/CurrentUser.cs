using System.Security.Claims;

namespace Freight.Api.Shared;

public interface ICurrentUser
{
    Guid UserId { get; }
    bool IsAuthenticated { get; }
    bool IsStaff { get; }
    bool IsInRole(string role);
}

public class CurrentUser(IHttpContextAccessor http) : ICurrentUser
{
    private ClaimsPrincipal? Principal => http.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid UserId =>
        Guid.TryParse(Principal?.FindFirstValue("sub"), out var id) ? id : throw new ForbiddenException("Not signed in");

    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;

    public bool IsStaff => IsInRole(Roles.Admin) || IsInRole(Roles.Support);
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Support = "Support";
}
