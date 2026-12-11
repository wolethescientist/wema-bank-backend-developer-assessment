using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Wema.Onboarding.Api.Infrastructure;
using Wema.Onboarding.Application;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    // Every request body here is a small JSON object, so a tight cap protects memory.
    kestrel.Limits.MaxRequestBodySize = 64 * 1024;
});

builder.Services
    .AddApplication(builder.Configuration)
    .AddInfrastructure(builder.Configuration, builder.Environment);

// Returning the OTP in a response is a testing convenience that must never reach production.
builder.Services.AddOptions<OtpOptions>()
    .Validate(
        o => !o.ExposeOtpInResponse || builder.Environment.IsDevelopment(),
        "Otp:ExposeOtpInResponse may only be enabled in the Development environment.");

builder.Services
    .AddControllers(options =>
    {
        // FluentValidation is the single source of validation rules, so turn off the implicit [Required].
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
        options.Filters.Add<FluentValidationFilter>();
    })
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(options =>
    {
        options.ClientErrorMapping[StatusCodes.Status429TooManyRequests] = new ClientErrorData
        {
            Title = "Too Many Requests",
            Link = "https://tools.ietf.org/html/rfc6585#section-4",
        };
        options.ClientErrorMapping[StatusCodes.Status503ServiceUnavailable] = new ClientErrorData
        {
            Title = "Service Unavailable",
            Link = "https://tools.ietf.org/html/rfc9110#section-15.6.4",
        };

        // Malformed JSON / unbindable values: same shape and "code" as FluentValidation failures.
        options.InvalidModelStateResponseFactory = context =>
        {
            var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
            var problem = factory.CreateValidationProblemDetails(context.HttpContext, context.ModelState);
            problem.Extensions["code"] = "request.validation_failed";
            return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        };
    });

builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Instance ??= $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";
    context.ProblemDetails.Extensions.TryAdd("traceId", Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddApiRateLimiting(builder.Configuration);

var swaggerEnabled = builder.Configuration.GetValue("Swagger:Enabled", builder.Environment.IsDevelopment());
if (swaggerEnabled)
{
    builder.Services.AddApiDocumentation();
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (swaggerEnabled)
{
    app.UseApiDocumentation();
}

app.UseRateLimiter();

app.MapControllers();

// Liveness: the process is up. Readiness: it can reach the database.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableRateLimiting();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).DisableRateLimiting();

await app.ApplyMigrationsIfEnabledAsync();
await app.RunAsync();

/// <summary>Entry point; public so integration tests can host the app with WebApplicationFactory.</summary>
public partial class Program;
