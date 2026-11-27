using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Shared;

/// <summary>Admin lists: <c>page</c> (1-based) and <c>pageSize</c> (default 50, max 200); the total goes in <c>X-Total-Count</c>.</summary>
public static class Paging
{
    public const int DefaultSize = 50;
    public const int MaxSize = 200;
    public const string TotalHeader = "X-Total-Count";

    /// <summary>Pages an already ordered query.</summary>
    public static async Task<List<T>> PageAsync<T>(this IQueryable<T> ordered, HttpContext http, int? page, int? pageSize)
    {
        var size = Math.Clamp(pageSize ?? DefaultSize, 1, MaxSize);
        var p = Math.Max(page ?? 1, 1);
        http.Response.Headers[TotalHeader] = (await ordered.CountAsync()).ToString();
        return await ordered.Skip((p - 1) * size).Take(size).ToListAsync();
    }
}
