using Azure.Identity;
using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Admin;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Delivery;
using Freight.Api.Modules.Disputes;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Modules.Shippers;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Files;
using Freight.Api.Shared.Jobs;
using Freight.Api.Shared.Settings;
using Hangfire;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Secrets (JWT key, Chapa keys, SMS token, FCM credentials, connection string) come from Key Vault in Azure.
if (config["KeyVault:Uri"] is { Length: > 0 } vaultUri)
    config.AddAzureKeyVault(new Uri(vaultUri), new DefaultAzureCredential());

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(config.GetConnectionString("Default"), sql => sql.UseNetTopologySuite()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // TLS ends at the Azure ingress / reverse proxy; trust its X-Forwarded-* headers.
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    // Admin web app origin(s) plus mobile app origins (Capacitor WebView, ionic serve).
    var origins = $"{config["Admin:Origin"]},{config["Cors:Origins"]}"
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders(Paging.TotalHeader);
}));

// Shared
builder.Services.AddScoped<IAuditLog, AuditLog>();
builder.Services.AddScoped<Freight.Api.Modules.Admin.IShipperWithdrawalNotice, Freight.Api.Modules.Admin.ShipperWithdrawalNotice>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.Configure<FileStoreOptions>(config.GetSection("Files"));
if (string.Equals(config["Files:Provider"], "Blob", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IFileStore, BlobFileStore>();
else
    builder.Services.AddSingleton<IFileStore, LocalFileStore>();

// Accounts, carriers, shippers, verification
builder.Services.AddAccounts(config);
builder.Services.AddScoped<ICarrierService, CarrierService>();
builder.Services.AddScoped<IShipperService, ShipperService>();
builder.Services.AddScoped<VerificationService>();
builder.Services.AddScoped<IVerificationService>(sp => sp.GetRequiredService<VerificationService>());
builder.Services.AddScoped<IPayoutAccountService>(sp => sp.GetRequiredService<VerificationService>());
builder.Services.AddScoped<IEligibilityService>(sp => sp.GetRequiredService<VerificationService>());

// Loads and bids
builder.Services.AddScoped<ILoadService, LoadService>();
builder.Services.AddScoped<ILoadSearch, LoadSearch>();
builder.Services.AddScoped<IBidService, BidService>();
builder.Services.AddScoped<IBidQueries, BidQueries>();
builder.Services.AddScoped<BidLoadHooks>();
builder.Services.AddScoped<ILoadViewerRule>(sp => sp.GetRequiredService<BidLoadHooks>());
builder.Services.AddScoped<ILoadCancelHook>(sp => sp.GetRequiredService<BidLoadHooks>());
builder.Services.AddScoped<INearbyAnnotator>(sp => sp.GetRequiredService<BidLoadHooks>());

// Notifications
builder.Services.AddScoped<INotifier, Notifier>();
builder.Services.AddSingleton<NotificationTemplates>();
builder.Services.AddScoped<ILoadPublishedHook, NearbyLoadNotifier>();
builder.Services.Configure<FcmOptions>(config.GetSection("Push:Fcm"));
if (!string.IsNullOrEmpty(config["Push:Fcm:CredentialsJson"]))
    builder.Services.AddSingleton<IPushSender, FcmPushSender>();
else
    builder.Services.AddSingleton<IPushSender, LoggingPushSender>();

// Payments, delivery, release, disputes
builder.Services.AddScoped<ILedger, Ledger>();
builder.Services.Configure<ChapaOptions>(config.GetSection("Chapa"));
builder.Services.AddHttpClient<IEscrowProvider, ChapaEscrowProvider>((sp, http) =>
    http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<ChapaOptions>>().Value.BaseUrl));
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<PaymentJobs>();
builder.Services.AddScoped<IDeliveryService, DeliveryService>();
builder.Services.AddScoped<IReleaseService, ReleaseService>();
builder.Services.AddScoped<ReleaseJobs>();
builder.Services.AddScoped<IRefundService, RefundService>();
builder.Services.AddScoped<IDisputeService, DisputeService>();

// Background jobs
var jobsEnabled = config.GetValue("Jobs:Enabled", true);
if (jobsEnabled)
{
    builder.Services.AddHangfire(h => h.UseSqlServerStorage(config.GetConnectionString("Default")));
    builder.Services.AddHangfireServer();
    builder.Services.AddSingleton<IJobScheduler, HangfireJobScheduler>();
}
else
{
    builder.Services.AddSingleton<IJobScheduler, DisabledJobScheduler>();
}

var devFakes = Freight.Api.Dev.DevFakes.Enabled(builder.Environment, config);
if (devFakes) Freight.Api.Dev.DevFakes.AddDevFakes(builder.Services);

var app = builder.Build();
if (!app.Environment.IsDevelopment())
    foreach (var warning in PayoutBankEndpoints.StartupWarnings(app.Configuration)) app.Logger.LogWarning("{Warning}", warning);

app.UseForwardedHeaders();
app.UseExceptionHandler();
if (app.Environment.IsProduction()) app.UseHsts();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapAuth();
app.MapStaffAuth();
app.MapCarriers();
app.MapVerification();
app.MapLoads();
app.MapBids();
app.MapCarrierBids();
app.MapPayoutBanks();
app.MapPayments();
app.MapDelivery();
app.MapDisputes();
app.MapNotifications();
app.MapGroup("/admin").RequireAuthorization(StaffAuthEndpoints.StaffPolicy).MapAdminVerification().MapAdminOps().MapAdminStaff().MapAdminSuspensions().MapAdminLookups();
LocalFileStore.MapEndpoint(app);
if (devFakes) Freight.Api.Dev.DevFakes.MapDevFakes(app);
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = (ctx, report) => ctx.Response.WriteAsync(
        report.Status == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy ? "ok" : "unhealthy"),
});

if (config.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

if (await SeedAdminCommand.TryRunAsync(app, args)) return;

if (jobsEnabled)
{
    // Job dashboard for admins only (needs an admin bearer token, e.g. through the admin panel or an authenticating proxy).
    app.MapHangfireDashboardWithAuthorizationPolicy(StaffAuthEndpoints.AdminPolicy, "/hangfire");
    var scheduler = app.Services.GetRequiredService<IJobScheduler>();
    scheduler.Recurring<PaymentJobs>("expire-loads", j => j.ExpireLoadsAsync(), "*/5 * * * *");
    scheduler.Recurring<PaymentJobs>("expire-stale-payments", j => j.ExpireStalePaymentsAsync(), "*/5 * * * *");
    scheduler.Recurring<ReleaseJobs>("retry-payouts", j => j.RetryPayoutsAsync(), "*/15 * * * *");
    scheduler.Recurring<ReleaseJobs>("auto-release-overdue", j => j.AutoReleaseOverdueAsync(), "7 * * * *");
}

app.Run();

public partial class Program;
