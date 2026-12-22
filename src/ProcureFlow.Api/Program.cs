using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using ProcureFlow.Api;
using ProcureFlow.Api.Endpoints;
using ProcureFlow.Api.Realtime;
using ProcureFlow.Api.Security;
using ProcureFlow.Application;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Platform;
using ProcureFlow.Infrastructure;
using ProcureFlow.Infrastructure.Jobs;
using ProcureFlow.Infrastructure.Persistence;
using ProcureFlow.Infrastructure.Seeding;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;
var dataPath = Path.GetFullPath(configuration["DataPath"] ?? "App_Data", builder.Environment.ContentRootPath);
var auth = AuthSetup.LoadSettings(configuration, builder.Environment, dataPath);
var runJobs = configuration.GetValue("Jobs:Enabled", true);

builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = AttachmentService.MaxBytes + 64 * 1024);
builder.Services.AddApplication().AddInfrastructure(configuration, auth, dataPath);
builder.Services.AddProcureFlowAuth(auth, configuration);
builder.Services.AddScoped<INotificationPusher, SignalRPusher>();
builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();
builder.Services.AddSignalR();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

if (runJobs)
{
    builder.Services.AddHangfire(h => h.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
        .UseSqlServerStorage(configuration.GetConnectionString("ProcureFlow"), new SqlServerStorageOptions
        {
            CommandBatchMaxTimeout = TimeSpan.FromMinutes(5),
            SlidingInvisibilityTimeout = TimeSpan.FromMinutes(5),
            QueuePollInterval = TimeSpan.Zero,
            UseRecommendedIsolationLevel = true,
            DisableGlobalLocks = true
        }));
    builder.Services.AddHangfireServer(o => o.WorkerCount = 2);
    builder.Services.AddSingleton<IOutboxSignal, OutboxSignal>();
}
else builder.Services.AddSingleton<IOutboxSignal, SilentOutboxSignal>();

if (configuration.GetValue<bool>("TrustForwardedHeaders"))
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });
}

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    if (configuration.GetValue<bool>("Database:Migrate"))
    {
        await database.MigrateAsync(CancellationToken.None);
        await database.EnsureBaselineAsync(CancellationToken.None);
    }
    if (app.Environment.IsDevelopment() && configuration.GetValue<bool>("Seed:Demo"))
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync(dataPath, CancellationToken.None);
}

if (configuration.GetValue<bool>("TrustForwardedHeaders")) app.UseForwardedHeaders();
app.UseMiddleware<RequestContextMiddleware>();
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseMiddleware<CsrfMiddleware>();
app.UseAuthorization();

var api = app.MapGroup("/api/v1");
api.MapAuth();
api.MapPurchasing();
api.MapPlatform();
if (app.Environment.IsDevelopment())
{
    api.MapDemoAccounts();
    app.MapOpenApi().AllowAnonymous();
}
app.MapHub<NotificationHub>("/hubs/notifications", o => o.CloseOnAuthenticationExpiration = true).Requires(Permissions.SignedIn);
app.MapHealthChecks("/health").AllowAnonymous();
app.MapFallback("/api/{**path}", (HttpContext c) => Errors.WriteAsync(c, 404, "not_found", "There is nothing at this address.", null)).AllowAnonymous();
if (File.Exists(Path.Combine(app.Environment.WebRootPath ?? "", "index.html"))) app.MapFallbackToFile("index.html").AllowAnonymous();

if (runJobs)
{
    var jobs = app.Services.GetRequiredService<IRecurringJobManager>();
    jobs.AddOrUpdate<BackgroundJobs>("deliver-notifications", j => j.DeliverOutboxAsync(CancellationToken.None), Cron.Minutely);
    jobs.AddOrUpdate<BackgroundJobs>("close-expired-rfqs", j => j.CloseExpiredRfqsAsync(CancellationToken.None), Cron.Minutely);
    jobs.AddOrUpdate<BackgroundJobs>("clean-up", j => j.CleanUpAsync(CancellationToken.None), Cron.Daily);
}

await app.RunAsync();

public partial class Program;
