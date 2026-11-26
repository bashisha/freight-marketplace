using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Freight.Api.Modules.Accounts;

namespace Freight.Api.IntegrationTests.Fakes;

public class FakeSmsSender : ISmsSender
{
    public ConcurrentQueue<(string To, string Text)> Sent { get; } = new();

    public Task SendAsync(string e164, string text)
    {
        Sent.Enqueue((e164, text));
        return Task.CompletedTask;
    }

    public string LastCodeFor(string e164) =>
        Regex.Match(Sent.Last(m => m.To == e164).Text, @"\b\d{6}\b").Value;
}
