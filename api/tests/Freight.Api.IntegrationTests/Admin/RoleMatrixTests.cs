using System.Net;
using System.Net.Http.Json;
using Freight.Api.Shared;

namespace Freight.Api.IntegrationTests.Admin;

/// <summary>Support may verify, resolve disputes and look things up; money, suspension, settings, audit and staff are Admin only.</summary>
public class RoleMatrixTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string Id = Guid.NewGuid().ToString();

    public static TheoryData<string, string> AdminOnly => new()
    {
        { "POST", $"/admin/users/{Id}/suspend" },
        { "POST", $"/admin/users/{Id}/unsuspend" },
        { "POST", $"/admin/users/{Id}/lock-out" },
        { "POST", $"/admin/users/{Id}/unlock" },
        { "GET", $"/admin/users/{Id}/active-jobs" },
        { "POST", $"/admin/carriers/{Id}/suspend" },
        { "POST", $"/admin/carriers/{Id}/unsuspend" },
        { "POST", $"/admin/trucks/{Id}/suspend" },
        { "POST", $"/admin/trucks/{Id}/unsuspend" },
        { "POST", $"/admin/payouts/{Id}/retry" },
        { "POST", $"/admin/refunds/{Id}/mark-done" },
        { "GET", "/admin/payments/orphaned" },
        { "POST", $"/admin/orphaned-payments/{Id}/resolve" },
        { "GET", "/admin/audit" },
        { "GET", "/admin/settings" },
        { "PUT", "/admin/settings" },
        { "POST", "/admin/truck-types" },
        { "POST", "/admin/cargo-types" },
        { "PATCH", $"/admin/truck-types/{Id}" },
        { "PATCH", $"/admin/cargo-types/{Id}" },
        { "GET", "/admin/truck-types" },
        { "GET", "/admin/cargo-types" },
        { "GET", "/admin/staff" },
        { "POST", "/admin/staff" },
    };

    public static TheoryData<string, string> SupportAllowed => new()
    {
        { "GET", "/admin/verification/queue" },
        { "GET", $"/admin/documents/{Id}/file" },
        { "POST", $"/admin/documents/{Id}/approve" },
        { "POST", $"/admin/documents/{Id}/reject" },
        { "POST", $"/admin/payout-accounts/{Id}/approve" },
        { "POST", $"/admin/payout-accounts/{Id}/reject" },
        { "GET", "/admin/disputes" },
        { "POST", $"/admin/disputes/{Id}/resolve" },
        { "GET", "/admin/loads" },
        { "GET", $"/admin/loads/{Id}" },
        { "GET", "/admin/users" },
        { "GET", "/admin/payouts" },
        { "GET", "/admin/refunds" },
        { "GET", $"/admin/disputes/{Id}" },
        { "GET", $"/admin/disputes/{Id}/photos/0" },
        { "GET", $"/admin/loads/{Id}/checkpoints/Delivery/photos/0" },
        { "GET", "/admin/carriers" },
        { "GET", $"/admin/carriers/{Id}" },
        { "GET", $"/admin/users/{Id}" },
    };

    private static HttpRequestMessage Request(string method, string path) =>
        new(new HttpMethod(method), path) { Content = method == "GET" ? null : JsonContent.Create(new { }) };

    [Theory]
    [MemberData(nameof(AdminOnly))]
    public async Task Support_ForbiddenOnAdminOnlyEndpoints(string method, string path)
    {
        var support = await StaffUsers.SignInAsync(factory, Roles.Support);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.SendAsync(Request(method, path))).StatusCode);
    }

    [Theory]
    [MemberData(nameof(SupportAllowed))]
    public async Task Support_AllowedOnSupportEndpoints(string method, string path)
    {
        var support = await StaffUsers.SignInAsync(factory, Roles.Support);
        var status = (await support.SendAsync(Request(method, path))).StatusCode;
        Assert.NotEqual(HttpStatusCode.Forbidden, status);
        Assert.NotEqual(HttpStatusCode.Unauthorized, status);
    }
}
