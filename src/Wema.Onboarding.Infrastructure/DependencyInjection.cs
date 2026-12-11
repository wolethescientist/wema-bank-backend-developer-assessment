using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Infrastructure.Banks;
using Wema.Onboarding.Infrastructure.Messaging;
using Wema.Onboarding.Infrastructure.Persistence;
using Wema.Onboarding.Infrastructure.Persistence.Repositories;
using Wema.Onboarding.Infrastructure.Security;

namespace Wema.Onboarding.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "OnboardingDb";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        AddPersistence(services);
        AddSecurity(services, configuration, environment);
        AddBankDirectory(services, configuration);

        services.AddSingleton<IOtpSender, LoggingOtpSender>();

        services.AddHealthChecks()
            .AddDbContextCheck<OnboardingDbContext>("database", tags: ["ready"]);

        return services;
    }

    private static void AddPersistence(IServiceCollection services)
    {
        // Pooled contexts are reset and reused instead of being allocated per request.
        // The connection string is read when the first context is built, so tests can override configuration.
        services.AddDbContextPool<OnboardingDbContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string '{ConnectionStringName}' is not configured. See README > Configuration.");
            }

            options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorNumbersToAdd: null));
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<OnboardingDbContext>());
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<IOtpChallengeRepository, OtpChallengeRepository>();
        services.AddScoped<ILocationRepository, LocationRepository>();
    }

    private static void AddSecurity(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<OtpSecurityOptions>()
            .Bind(configuration.GetSection(OtpSecurityOptions.SectionName))
            .Validate(
                o => string.IsNullOrEmpty(o.HashingKey)
                    ? environment.IsDevelopment()
                    : o.HashingKey.Length >= OtpSecurityOptions.MinimumKeyLength,
                $"Otp:HashingKey must be at least {OtpSecurityOptions.MinimumKeyLength} characters, and is required outside Development.")
            .ValidateOnStart();

        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
        services.AddSingleton<IOtpGenerator, RandomOtpGenerator>();
        services.AddSingleton<IOtpHasher, HmacOtpHasher>();
    }

    private static void AddBankDirectory(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AlatApiOptions>()
            .Bind(configuration.GetSection(AlatApiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // IHttpClientFactory pools and recycles handlers, avoiding socket exhaustion and stale DNS.
        services.AddHttpClient<IBankDirectoryClient, AlatBankDirectoryClient>((sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<AlatApiOptions>>().Value;
                client.BaseAddress = new Uri(options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/");
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
                if (!string.IsNullOrWhiteSpace(options.SubscriptionKey))
                {
                    client.DefaultRequestHeaders.Add("Ocp-Apim-Subscription-Key", options.SubscriptionKey);
                }
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
            })
            // Retries with jittered backoff, per-attempt and total timeouts, and a circuit breaker.
            .AddStandardResilienceHandler(options =>
            {
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(10);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(30);
            });
    }
}
