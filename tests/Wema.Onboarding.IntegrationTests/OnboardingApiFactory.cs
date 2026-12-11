using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.MsSql;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Banks;

namespace Wema.Onboarding.IntegrationTests;

/// <summary>
/// Hosts the real API in memory against a throwaway SQL Server container (requires Docker).
/// The app applies its migrations on startup, exactly as in a local run. Only the external bank API is faked.
/// </summary>
public sealed class OnboardingApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly MsSqlContainer _sqlServer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public FakeBankDirectoryClient Banks { get; } = new();

    private string ConnectionString { get; set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _sqlServer.StartAsync();

        // Use a dedicated database rather than 'master'.
        ConnectionString = new SqlConnectionStringBuilder(_sqlServer.GetConnectionString())
        {
            InitialCatalog = "WemaOnboardingIntegrationTests",
        }.ConnectionString;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _sqlServer.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:OnboardingDb", ConnectionString);
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "true");
        builder.UseSetting("Otp:ExposeOtpInResponse", "true");
        builder.UseSetting("RateLimiting:OtpPermitLimit", "100000");
        builder.UseSetting("RateLimiting:GlobalPermitsPerMinute", "100000");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IBankDirectoryClient>();
            services.AddSingleton<IBankDirectoryClient>(Banks);
        });
    }
}

public sealed class FakeBankDirectoryClient : IBankDirectoryClient
{
    public bool Fail { get; set; }

    public Task<IReadOnlyList<BankResponse>> GetBanksAsync(CancellationToken cancellationToken) =>
        Fail
            ? Task.FromException<IReadOnlyList<BankResponse>>(new BankDirectoryUnavailableException("simulated outage"))
            : Task.FromResult<IReadOnlyList<BankResponse>>(
            [
                new BankResponse("WEMA BANK", "035", "https://example.com/035.png"),
                new BankResponse("ACCESS BANK", "044", null),
            ]);
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<OnboardingApiFactory>
{
    public const string Name = "api";
}
