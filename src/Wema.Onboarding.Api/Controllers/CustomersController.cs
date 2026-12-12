using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wema.Onboarding.Api.Infrastructure;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;

namespace Wema.Onboarding.Api.Controllers;

/// <summary>Customer onboarding (with phone OTP verification) and retrieval of onboarded customers.</summary>
[Route("api/v1/customers")]
[Tags("Customers")]
public sealed class CustomersController(
    ICustomerOnboardingService onboarding,
    ICustomerQueryService queries) : ApiControllerBase
{
    /// <summary>Step 1: start onboarding.</summary>
    /// <remarks>
    /// Validates the details (including that the LGA belongs to the chosen state), saves the customer as
    /// <c>PendingVerification</c> and sends an OTP to the phone number (simulated: it is written to the log).
    /// Onboarding is not complete until the OTP is verified with <c>POST /api/v1/customers/onboarding/verify-otp</c>.
    ///
    /// The response contains a <c>verificationToken</c>; send it with the OTP in step 2.
    /// Submitting again with the same phone number before verifying replaces the pending details, sends a new
    /// OTP (subject to the resend cooldown) and makes the previous token stop working.
    /// </remarks>
    /// <response code="202">OTP sent; onboarding is waiting for verification.</response>
    /// <response code="400">Invalid input, unknown state/LGA, or the LGA is not in the selected state.</response>
    /// <response code="409">The phone number or email already belongs to another customer.</response>
    /// <response code="429">An OTP was sent too recently, or too many requests from this client.</response>
    [HttpPost("onboarding")]
    [EnableRateLimiting(RateLimitingSetup.OtpPolicy)]
    [ProducesResponseType<OtpDispatchResponse>(StatusCodes.Status202Accepted, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<IActionResult> StartOnboarding(OnboardCustomerRequest request, CancellationToken cancellationToken)
    {
        var result = await onboarding.StartOnboardingAsync(request, cancellationToken);
        return result.IsSuccess ? Accepted(result.Value) : Problem(result.Error);
    }

    /// <summary>Step 2: verify the phone number and complete onboarding.</summary>
    /// <remarks>
    /// Needs the phone number, the OTP and the <c>verificationToken</c> from the latest onboarding or resend-otp
    /// response. OTPs expire after 5 minutes and lock after 5 wrong attempts (both configurable); request a new
    /// one with <c>POST /api/v1/customers/onboarding/resend-otp</c>.
    /// </remarks>
    /// <response code="200">Phone number verified; the customer is now onboarded.</response>
    /// <response code="400">Incorrect, expired or locked OTP, or a token that is not the latest (see the <c>code</c> field).</response>
    /// <response code="404">No onboarding was started for this phone number.</response>
    /// <response code="409">Onboarding was already completed, or a concurrent request changed it.</response>
    /// <response code="429">Too many requests from this client.</response>
    [HttpPost("onboarding/verify-otp")]
    [EnableRateLimiting(RateLimitingSetup.OtpPolicy)]
    [ProducesResponseType<CustomerResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<IActionResult> VerifyOtp(VerifyOtpRequest request, CancellationToken cancellationToken)
    {
        var result = await onboarding.VerifyOtpAsync(request, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error);
    }

    /// <summary>Send a new OTP for a pending onboarding.</summary>
    /// <remarks>Needs the <c>verificationToken</c> from the latest response; the reply contains a new one.</remarks>
    /// <response code="202">A new OTP was sent; any previous OTP and token no longer work.</response>
    /// <response code="400">Invalid phone number, or a token that is not the latest.</response>
    /// <response code="404">No onboarding was started for this phone number.</response>
    /// <response code="409">Onboarding was already completed.</response>
    /// <response code="429">The resend cooldown has not elapsed (see the <c>Retry-After</c> header).</response>
    [HttpPost("onboarding/resend-otp")]
    [EnableRateLimiting(RateLimitingSetup.OtpPolicy)]
    [ProducesResponseType<OtpDispatchResponse>(StatusCodes.Status202Accepted, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<IActionResult> ResendOtp(ResendOtpRequest request, CancellationToken cancellationToken)
    {
        var result = await onboarding.ResendOtpAsync(request, cancellationToken);
        return result.IsSuccess ? Accepted(result.Value) : Problem(result.Error);
    }

    /// <summary>List customers who have completed onboarding.</summary>
    /// <remarks>Newest first. Paginated so the response size stays bounded as the customer base grows.</remarks>
    /// <response code="200">A page of onboarded customers.</response>
    /// <response code="400">Invalid paging parameters.</response>
    [HttpGet]
    [ProducesResponseType<PagedResponse<CustomerResponse>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<PagedResponse<CustomerResponse>>> GetOnboardedCustomers(
        [FromQuery] PageRequest paging,
        CancellationToken cancellationToken) =>
        await queries.GetOnboardedCustomersAsync(paging, cancellationToken);

    /// <summary>Get one onboarded customer.</summary>
    /// <response code="200">The customer.</response>
    /// <response code="404">No onboarded customer has this id.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<CustomerResponse>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetOnboardedCustomer(Guid id, CancellationToken cancellationToken)
    {
        var result = await queries.GetOnboardedCustomerAsync(id, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error);
    }
}
