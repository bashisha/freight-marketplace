namespace Freight.Api.Modules.Accounts;

public interface ISmsSender
{
    Task SendAsync(string e164, string text);
}

public class AfroMessageOptions
{
    public string? Token { get; set; }
    public string? IdentifierId { get; set; }
    public string? SenderId { get; set; }
    public string BaseUrl { get; set; } = "https://api.afromessage.com/api/";
}

/// <summary>
/// Sends SMS through AfroMessage (Ethiopian A2P gateway). Check the request shape against AfroMessage's current
/// API docs before going live; the sender ID must be registered with the Ethiopian Communications Authority.
/// </summary>
public class AfroMessageSmsSender(HttpClient http, Microsoft.Extensions.Options.IOptions<AfroMessageOptions> options) : ISmsSender
{
    public async Task SendAsync(string e164, string text)
    {
        var o = options.Value;
        var url = $"send?from={Uri.EscapeDataString(o.IdentifierId ?? "")}&sender={Uri.EscapeDataString(o.SenderId ?? "")}" +
                  $"&to={Uri.EscapeDataString(e164)}&message={Uri.EscapeDataString(text)}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new("Bearer", o.Token);
        using var res = await http.SendAsync(req);
        res.EnsureSuccessStatusCode();
    }
}

/// <summary>Development fallback when no SMS provider is configured: writes the message to the log.</summary>
public class LoggingSmsSender(ILogger<LoggingSmsSender> log) : ISmsSender
{
    public Task SendAsync(string e164, string text)
    {
        log.LogWarning("SMS (not sent, no provider configured) to {Phone}: {Text}", e164, text);
        return Task.CompletedTask;
    }
}
