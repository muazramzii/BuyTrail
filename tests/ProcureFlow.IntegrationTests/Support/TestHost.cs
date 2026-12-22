using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProcureFlow.Infrastructure.Persistence;

namespace ProcureFlow.IntegrationTests.Support;

/// <summary>
/// One real API over one real SQL Server database for the whole run. Every test builds its own department,
/// budget and people, so test classes can run in parallel against the shared database.
/// </summary>
public sealed class TestHost : WebApplicationFactory<Program>
{
    private static readonly Lazy<TestHost> Shared = new(Start, LazyThreadSafetyMode.ExecutionAndPublication);
    private readonly string _database = $"ProcureFlow_Test_{Guid.NewGuid():N}";
    private readonly string _data = Path.Combine(Path.GetTempPath(), $"procureflow-tests-{Guid.NewGuid():N}");

    public static TestHost Instance => Shared.Value;

    private string Connection(string database) => new SqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable("PROCUREFLOW_TEST_SQL") ?? @"Server=(localdb)\MSSQLLocalDB;Integrated Security=True;TrustServerCertificate=True")
    { InitialCatalog = database, MaxPoolSize = 60 }.ConnectionString;

    private static TestHost Start()
    {
        var host = Isolated();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => host.DropDatabase();
        return host;
    }

    /// <summary>A host with its own database. The caller drops it.</summary>
    public static TestHost Isolated()
    {
        var host = new TestHost();
        _ = host.Services;
        return host;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:ProcureFlow", Connection(_database));
        builder.UseSetting("DataPath", _data);
        builder.UseSetting("Auth:SigningKey", Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Database:Migrate", "true");
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("RateLimits:SignInPerMinute", "10000");
    }

    public HttpClient Client() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false
    });

    /// <summary>Runs code against the database outside the API, for arranging data and checking what was stored.</summary>
    public async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public Task<T> DbAsync<T>(Func<AppDbContext, Task<T>> action) => InScopeAsync(s => action(s.GetRequiredService<AppDbContext>()));

    public string DataPath => _data;

    public void DropDatabase()
    {
        try
        {
            SqlConnection.ClearAllPools();
            using var connection = new SqlConnection(Connection("master"));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"IF DB_ID('{_database}') IS NOT NULL BEGIN ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; END";
            command.ExecuteNonQuery();
            if (Directory.Exists(_data)) Directory.Delete(_data, true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not remove test database {_database}: {ex.Message}");
        }
    }
}
