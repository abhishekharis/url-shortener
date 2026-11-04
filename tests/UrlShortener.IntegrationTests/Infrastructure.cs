using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;
using UrlShortener.Infrastructure;

namespace UrlShortener.IntegrationTests;

/// <summary>One real SQL Server container shared by every test class in the "db" collection.</summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition("db")]
public class DbCollection : ICollectionFixture<SqlServerFixture>;

/// <summary>The real app (all middleware, EF migrations, background services) pointed at the test database.</summary>
public sealed class AppFactory(string connectionString, int createPerMinute = 1_000) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // plain HTTP, no HTTPS redirect
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("RateLimits:CreatePerMinute", createPerMinute.ToString());
        builder.UseSetting("Clicks:IpHashSalt", "integration-tests");
    }

    public HttpClient CreateNoRedirectClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>Runs a statement directly against the database, e.g. to back-date an expiry.</summary>
    public async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}

public static class Eventually
{
    /// <summary>Clicks are written by a background batcher, so assertions on them have to wait.</summary>
    public static async Task<T> WaitForAsync<T>(Func<Task<T>> read, Func<T, bool> done, int timeoutSeconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > deadline) return value;
            await Task.Delay(250);
        }
    }
}
