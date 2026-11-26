using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Shippers;
using Freight.Api.Modules.Payments;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(config.GetConnectionString("Default"), sql => sql.UseNetTopologySuite()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>();

// Modules
builder.Services.AddAccounts(config);
builder.Services.AddScoped<ICarrierService, CarrierService>();
builder.Services.AddScoped<IShipperService, ShipperService>();

// Shared
builder.Services.AddScoped<IAuditLog, AuditLog>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
// Payments
builder.Services.AddScoped<ILedger, Ledger>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapAuth();
app.MapStaffAuth();
app.MapCarriers();
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = (ctx, report) => ctx.Response.WriteAsync(report.Status == Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy ? "ok" : "unhealthy"),
});

if (config.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

if (await SeedAdminCommand.TryRunAsync(app, args)) return;

app.Run();

public partial class Program;
