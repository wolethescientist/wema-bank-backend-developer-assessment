using Wema.Onboarding.Application.Common;

namespace Wema.Onboarding.Application.Locations;

public static class LocationErrors
{
    public static Error StateNotFound(int stateId) =>
        Error.Validation("location.state_not_found", $"State with id {stateId} does not exist.", "stateId");

    public static Error LgaNotFound(int lgaId) =>
        Error.Validation("location.lga_not_found", $"LGA with id {lgaId} does not exist.", "lgaId");

    public static Error LgaNotInState(string lgaName, string stateName) =>
        Error.Validation("location.lga_not_in_state", $"'{lgaName}' is not an LGA in {stateName} State.", "lgaId");

    public static Error StateNotFoundResource(int stateId) =>
        new("location.state_not_found", $"State with id {stateId} does not exist.", ErrorType.NotFound);
}
