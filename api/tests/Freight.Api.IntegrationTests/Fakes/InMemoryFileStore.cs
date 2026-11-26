using System.Collections.Concurrent;
using Freight.Api.Shared.Files;

namespace Freight.Api.IntegrationTests.Fakes;

public class InMemoryFileStore : IFileStore
{
    public ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> Files { get; } = new();

    public async Task<string> SaveAsync(Stream content, string contentType, string category)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms);
        var key = $"{category}/{Guid.NewGuid():N}";
        Files[key] = (ms.ToArray(), contentType);
        return key;
    }

    public Task<Uri> GetReadUrlAsync(string key, TimeSpan ttl) => Task.FromResult(new Uri($"https://files.test/{key}?ttl={ttl.TotalSeconds}"));
}
