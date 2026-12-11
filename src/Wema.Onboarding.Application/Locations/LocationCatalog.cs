using System.Collections.Frozen;
using System.ComponentModel;
using System.Text.Json.Serialization;
using Wema.Onboarding.Application.Common;

namespace Wema.Onboarding.Application.Locations;

/// <summary>
/// In-memory snapshot of all states and LGAs (37 states, 774 LGAs — a few KB).
/// Lookups are O(1) frozen dictionaries, so validating a state/LGA pair costs no database round trip.
/// Marked immutable so the cache can hand out this one instance instead of copying it per request.
/// </summary>
[ImmutableObject(true)]
public sealed class LocationCatalog
{
    private readonly FrozenDictionary<int, StateWithLgas> _statesById;
    private readonly FrozenDictionary<int, (string Name, int StateId)> _lgasById;

    public LocationCatalog(IReadOnlyList<StateWithLgas> states)
    {
        ArgumentNullException.ThrowIfNull(states);

        States = states;
        StateSummaries = [.. states.Select(s => new StateResponse(s.Id, s.Name, s.Code))];
        _statesById = states.ToFrozenDictionary(s => s.Id);
        _lgasById = states
            .SelectMany(s => s.Lgas, (state, lga) => (lga.Id, Value: (lga.Name, StateId: state.Id)))
            .ToFrozenDictionary(x => x.Id, x => x.Value);
    }

    public IReadOnlyList<StateWithLgas> States { get; }

    [JsonIgnore]
    public IReadOnlyList<StateResponse> StateSummaries { get; }

    public bool TryGetState(int stateId, out StateWithLgas state) =>
        _statesById.TryGetValue(stateId, out state!);

    /// <summary>Checks that both locations exist and that the LGA belongs to the state.</summary>
    public Result<Residence> ResolveResidence(int stateId, int lgaId)
    {
        if (!_statesById.TryGetValue(stateId, out var state))
        {
            return LocationErrors.StateNotFound(stateId);
        }

        if (!_lgasById.TryGetValue(lgaId, out var lga))
        {
            return LocationErrors.LgaNotFound(lgaId);
        }

        if (lga.StateId != stateId)
        {
            return LocationErrors.LgaNotInState(lga.Name, state.Name);
        }

        return new Residence(new LocationReference(state.Id, state.Name), new LocationReference(lgaId, lga.Name));
    }
}
