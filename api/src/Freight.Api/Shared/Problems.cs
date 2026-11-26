using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Freight.Api.Shared;

/// <summary>A business-rule violation. Mapped to a ProblemDetails response carrying <see cref="Code"/>.</summary>
public class DomainException(string code, string message, int statusCode = StatusCodes.Status409Conflict)
    : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public object? Details { get; init; }
}

/// <summary>The resource doesn't exist or the caller isn't allowed to know it exists.</summary>
public class NotFoundException(string message = "Not found") : DomainException("not_found", message, StatusCodes.Status404NotFound);

public class ForbiddenException(string message = "Forbidden") : DomainException("forbidden", message, StatusCodes.Status403Forbidden);

public class DomainExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        if (exception is not DomainException ex) return false;
        http.Response.StatusCode = ex.StatusCode;
        var details = new ProblemDetails { Status = ex.StatusCode, Title = ex.Message };
        details.Extensions["code"] = ex.Code;
        if (ex.Details is not null) details.Extensions["details"] = ex.Details;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = details, Exception = ex });
    }
}
