using Freight.Api.IntegrationTests.Fakes;
using Freight.Api.Modules.Accounts;
using Freight.Api.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Freight.Api.IntegrationTests;

/// <summary>Boots the API against a fresh LocalDB database per fixture instance.</summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _dbName = $"freight_test_{Guid.NewGuid():N}";
    public FakeSmsSender Sms { get; } = new();
    public InMemoryFileStore Files { get; } = new();
    public FakeEscrowProvider Escrow { get; } = new();
    public FakeJobScheduler Jobs { get; } = new();
    public FakePushSender Push { get; } = new();
    public FakeTimeProvider Clock { get; }= new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));

    public string ConnectionString =>
        $@"Server=(localdb)\MSSQLLocalDB;Database={_dbName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // UseSetting applies before Program reads configuration, unlike ConfigureAppConfiguration under minimal hosting.
        foreach (var (key, value) in new Dictionary<string, string>
                 {
                     ["ConnectionStrings:Default"] = ConnectionString,
                     ["Jobs:Enabled"] = "false",
                     ["Database:MigrateOnStartup"] = "false",
                     ["Jwt:Issuer"] = "freight-test",
                     ["Jwt:Audience"] = "freight-test",
                     ["Jwt:SigningKey"] = "test-signing-key-that-is-long-enough-for-hs256-0123456789",
                     ["RateLimit:AuthPerMinute"] = "100000",
                     ["Admin:Origin"] = "https://admin.freight.test",
                 })
            builder.UseSetting(key, value);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<ISmsSender>();
            services.AddSingleton<ISmsSender>(Sms);
            services.RemoveAll<Freight.Api.Shared.Files.IFileStore>();
            services.AddSingleton<Freight.Api.Shared.Files.IFileStore>(Files);
            services.RemoveAll<Freight.Api.Modules.Payments.IEscrowProvider>();
            services.AddSingleton<Freight.Api.Modules.Payments.IEscrowProvider>(Escrow);
            services.RemoveAll<Freight.Api.Shared.Jobs.IJobScheduler>();
            services.AddSingleton<Freight.Api.Shared.Jobs.IJobScheduler>(Jobs);
            services.RemoveAll<Freight.Api.Modules.Notifications.IPushSender>();
            services.AddSingleton<Freight.Api.Modules.Notifications.IPushSender>(Push);
            ConfigureTestServices(services);
        });
    }

    /// <summary>Hook for later tasks to swap external services for fakes.</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services) { }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        using (var scope = Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeletedAsync();
        await base.DisposeAsync();
    }

    public async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
