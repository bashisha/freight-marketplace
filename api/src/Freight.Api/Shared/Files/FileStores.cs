using System.Security.Cryptography;
using System.Text;
using Azure.Storage.Blobs;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;

namespace Freight.Api.Shared.Files;

public interface IFileStore
{
    /// <summary>Stores the content privately and returns its key.</summary>
    Task<string> SaveAsync(Stream content, string contentType, string category);
    /// <summary>A short-lived URL that lets the holder read the file.</summary>
    Task<Uri> GetReadUrlAsync(string key, TimeSpan ttl);
}

public static class FileRules
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public static readonly string[] DocumentTypes = ["image/jpeg", "image/png", "application/pdf"];
    public static readonly string[] PhotoTypes = ["image/jpeg", "image/png"];

    public static void Validate(IFormFile? file, string[] allowedTypes)
    {
        if (file is null || file.Length == 0)
            throw new DomainException("file_invalid", "Attach a file.", StatusCodes.Status422UnprocessableEntity);
        if (!allowedTypes.Contains(file.ContentType, StringComparer.OrdinalIgnoreCase))
            throw new DomainException("file_invalid", $"Allowed file types: {string.Join(", ", allowedTypes)}.", StatusCodes.Status422UnprocessableEntity);
        if (file.Length > MaxBytes)
            throw new DomainException("file_invalid", "Files must be 10 MB or smaller.", StatusCodes.Status422UnprocessableEntity);
    }

    public static string Extension(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "application/pdf" => ".pdf",
        _ => "",
    };
}

public class FileStoreOptions
{
    public string Provider { get; set; } = "Local";
    public string LocalRoot { get; set; } = "uploads";
    public string? LocalSigningKey { get; set; }
    public string? BlobConnectionString { get; set; }
    public string BlobContainer { get; set; } = "freight-files";
}

/// <summary>Development / on-prem store on local disk; files are served by <c>/files/...</c> with an HMAC-signed, expiring URL.</summary>
public class LocalFileStore(IOptions<FileStoreOptions> options, IConfiguration config, IWebHostEnvironment env, TimeProvider clock) : IFileStore
{
    private string Root => Path.GetFullPath(Path.Combine(env.ContentRootPath, options.Value.LocalRoot));
    private byte[] Key => Encoding.UTF8.GetBytes(options.Value.LocalSigningKey ?? config["Jwt:SigningKey"] ?? throw new InvalidOperationException("No file signing key"));

    public async Task<string> SaveAsync(Stream content, string contentType, string category)
    {
        var key = $"{category}/{clock.GetUtcNow():yyyy/MM}/{Guid.NewGuid():N}{FileRules.Extension(contentType)}";
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = File.Create(path);
        await content.CopyToAsync(file);
        return key;
    }

    public Task<Uri> GetReadUrlAsync(string key, TimeSpan ttl)
    {
        var exp = (clock.GetUtcNow() + ttl).ToUnixTimeSeconds();
        return Task.FromResult(new Uri($"/files/{key}?exp={exp}&sig={Sign(key, exp)}", UriKind.Relative));
    }

    public bool TryOpen(string key, long exp, string sig, out string path)
    {
        path = "";
        if (exp < clock.GetUtcNow().ToUnixTimeSeconds()) return false;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(key, exp)), Encoding.ASCII.GetBytes(sig ?? ""))) return false;
        path = PathFor(key);
        return File.Exists(path);
    }

    private string PathFor(string key)
    {
        var path = Path.GetFullPath(Path.Combine(Root, key));
        if (!path.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) throw new NotFoundException();
        return path;
    }

    private string Sign(string key, long exp) =>
        Convert.ToHexString(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"{key}|{exp}")));

    public static void MapEndpoint(IEndpointRouteBuilder app) =>
        app.MapGet("/files/{**key}", (string key, long exp, string sig, IFileStore store) =>
            store is LocalFileStore local && local.TryOpen(key, exp, sig, out var path)
                ? Results.File(path, ContentType(path))
                : Results.NotFound());

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream",
    };
}

/// <summary>Azure Blob Storage (private container, SAS read URLs). Needs an account-key connection string to sign SAS.</summary>
public class BlobFileStore(IOptions<FileStoreOptions> options, TimeProvider clock) : IFileStore
{
    private BlobContainerClient Container => new(options.Value.BlobConnectionString, options.Value.BlobContainer);

    public async Task<string> SaveAsync(Stream content, string contentType, string category)
    {
        var container = Container;
        await container.CreateIfNotExistsAsync();
        var key = $"{category}/{clock.GetUtcNow():yyyy/MM}/{Guid.NewGuid():N}{FileRules.Extension(contentType)}";
        await container.GetBlobClient(key).UploadAsync(content, new Azure.Storage.Blobs.Models.BlobHttpHeaders { ContentType = contentType });
        return key;
    }

    public Task<Uri> GetReadUrlAsync(string key, TimeSpan ttl) =>
        Task.FromResult(Container.GetBlobClient(key).GenerateSasUri(BlobSasPermissions.Read, clock.GetUtcNow() + ttl));
}
