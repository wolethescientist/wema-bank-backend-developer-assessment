using Microsoft.AspNetCore.Mvc;
using Wema.Onboarding.Application.Locations;

namespace Wema.Onboarding.Api.Controllers;

/// <summary>Nigerian states and LGAs: the reference data used when onboarding.</summary>
[Route("api/v1/states")]
[Tags("Locations")]
public sealed class LocationsController(ILocationService locations) : ApiControllerBase
{
    private const int OneDayInSeconds = 86_400;

    /// <summary>List all 36 states and the FCT.</summary>
    /// <response code="200">All states, alphabetically.</response>
    [HttpGet]
    [ResponseCache(Duration = OneDayInSeconds, Location = ResponseCacheLocation.Any)]
    [ProducesResponseType<IReadOnlyList<StateResponse>>(StatusCodes.Status200OK, "application/json")]
    public async Task<ActionResult<IReadOnlyList<StateResponse>>> GetStates(CancellationToken cancellationToken) =>
        Ok(await locations.GetStatesAsync(cancellationToken));

    /// <summary>List the LGAs in a state.</summary>
    /// <param name="stateId">Id from <c>GET /api/v1/states</c>.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <response code="200">The state's LGAs, alphabetically.</response>
    /// <response code="404">No state has this id.</response>
    [HttpGet("{stateId:int}/lgas")]
    [ResponseCache(Duration = OneDayInSeconds, Location = ResponseCacheLocation.Any)]
    [ProducesResponseType<IReadOnlyList<LgaResponse>>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<IActionResult> GetLgas(int stateId, CancellationToken cancellationToken)
    {
        var result = await locations.GetLgasAsync(stateId, cancellationToken);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error);
    }
}
