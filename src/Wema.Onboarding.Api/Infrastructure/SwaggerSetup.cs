using Microsoft.OpenApi;

namespace Wema.Onboarding.Api.Infrastructure;

internal static class SwaggerSetup
{
    public static IServiceCollection AddApiDocumentation(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Wema Bank Customer Onboarding API",
                Version = "v1",
                Description =
                    "Customer onboarding with phone-number OTP verification, retrieval of onboarded customers, " +
                    "Nigerian state/LGA reference data, and the bank list from the ALAT tech-test API.\n\n" +
                    "**Onboarding flow:** `POST /api/v1/customers/onboarding` → read the OTP (from the response in " +
                    "Development, or from the API log) → `POST /api/v1/customers/onboarding/verify-otp`.\n\n" +
                    "Errors use RFC 9457 problem details; the `code` field identifies the exact failure.",
            });

            // XML comments from the API and Application assemblies (controllers, DTOs, examples).
            foreach (var xml in Directory.EnumerateFiles(AppContext.BaseDirectory, "Wema.Onboarding.*.xml"))
            {
                options.IncludeXmlComments(xml, includeControllerXmlComments: true);
            }

            options.SupportNonNullableReferenceTypes();
            options.DescribeAllParametersInCamelCase();
            options.UseInlineDefinitionsForEnums();
        });

        return services;
    }

    public static WebApplication UseApiDocumentation(this WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Wema Onboarding API v1");
            options.DocumentTitle = "Wema Bank Customer Onboarding API";
            options.DisplayRequestDuration();
        });

        // The root URL takes reviewers straight to the docs.
        app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
        return app;
    }
}
