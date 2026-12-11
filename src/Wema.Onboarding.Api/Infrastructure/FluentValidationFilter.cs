using System.Collections.Concurrent;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Wema.Onboarding.Api.Infrastructure;

/// <summary>
/// Runs the registered FluentValidation validator for each action argument before the action executes,
/// and short-circuits with a 400 <see cref="ValidationProblemDetails"/> if any rule fails.
/// </summary>
internal sealed class FluentValidationFilter(IServiceProvider services, ProblemDetailsFactory problemDetailsFactory)
    : IAsyncActionFilter
{
    // Avoids rebuilding the closed generic type on every request.
    private static readonly ConcurrentDictionary<Type, Type> ValidatorTypes = new();

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ModelStateDictionary? errors = null;

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
            {
                continue;
            }

            var validatorType = ValidatorTypes.GetOrAdd(argument.GetType(), static t => typeof(IValidator<>).MakeGenericType(t));
            if (services.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(
                new ValidationContext<object>(argument),
                context.HttpContext.RequestAborted);

            foreach (var failure in result.Errors)
            {
                errors ??= new ModelStateDictionary();
                errors.AddModelError(JsonNamingPolicy.CamelCase.ConvertName(failure.PropertyName), failure.ErrorMessage);
            }
        }

        if (errors is null)
        {
            await next();
            return;
        }

        var problem = problemDetailsFactory.CreateValidationProblemDetails(
            context.HttpContext,
            errors,
            StatusCodes.Status400BadRequest,
            detail: "One or more fields are invalid.");
        problem.Extensions["code"] = "request.validation_failed";

        context.Result = new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { "application/problem+json" },
        };
    }
}
