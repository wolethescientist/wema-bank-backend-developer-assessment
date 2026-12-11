using Microsoft.AspNetCore.Mvc;
using Wema.Onboarding.Application.Banks;

namespace Wema.Onboarding.Api.Controllers;

/// <summary>Banks, from the ALAT tech-test API's "Get Banks" endpoint.</summary>
[Route("api/v1/banks")]
[Tags("Banks")]
public sealed class BanksController(IBankService banks) : ApiControllerBase
{
    /// <summary>List existing banks.</summary>
    /// <remarks>
    /// Proxies <c>GET /alat-test/api/Shared/GetAllBanks</c> on the ALAT API gateway. Results are cached
    /// in memory (1 hour by default) because the upstream call is slow and the list rarely changes.
    /// </remarks>
    /// <response code="200">All banks returned by the ALAT directory.</response>
    /// <response code="503">The ALAT directory is unavailable and nothing is cached.</response>
    [HttpGet]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
    [ProducesResponseType<IReadOnlyList<BankResponse>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> GetBanks(CancellationToken cancellationToken)
    {
        var result = await banks.GetBanksAsync(cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error);
    }
}
