using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wema.Onboarding.Application.Banks;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Application.Locations;

namespace Wema.Onboarding.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Options are validated at startup so a bad configuration fails fast instead of mid-request.
        services.AddOptions<OtpOptions>()
            .Bind(configuration.GetSection(OtpOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<OnboardingOptions>()
            .Bind(configuration.GetSection(OnboardingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<BankDirectoryOptions>()
            .Bind(configuration.GetSection(BankDirectoryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHybridCache();
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<OtpIssuer>();
        services.AddScoped<ICustomerOnboardingService, CustomerOnboardingService>();
        services.AddScoped<ICustomerQueryService, CustomerQueryService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddSingleton<LastKnownBankList>();
        services.AddScoped<IBankService, BankService>();

        services.AddValidatorsFromAssemblyContaining<OnboardCustomerRequestValidator>(ServiceLifetime.Singleton, includeInternalTypes: false);

        return services;
    }
}
