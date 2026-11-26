using System.Collections.Concurrent;
using Freight.Api.Modules.Notifications;

namespace Freight.Api.IntegrationTests.Fakes;

public class FakePushSender : IPushSender
{
    public record Push(string Token, string Title, string Body, IReadOnlyDictionary<string, string> Data);

    public ConcurrentQueue<Push> Sent { get; } = new();
    public bool Throw;
    public ConcurrentDictionary<string, bool> InvalidTokens { get; } = new();

    public Task<PushResult> SendAsync(string deviceToken, string title, string body, IReadOnlyDictionary<string, string> data)
    {
        if (Throw) throw new HttpRequestException("FCM unreachable");
        if (InvalidTokens.ContainsKey(deviceToken)) return Task.FromResult(PushResult.InvalidToken);
        Sent.Enqueue(new Push(deviceToken, title, body, data));
        return Task.FromResult(PushResult.Ok);
    }

    public IEnumerable<Push> To(string token, NotificationType type) =>
        Sent.Where(p => p.Token == token && p.Data.TryGetValue("type", out var t) && t == type.ToString());
}
