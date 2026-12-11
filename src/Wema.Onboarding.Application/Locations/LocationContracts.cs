namespace Wema.Onboarding.Application.Locations;

/// <summary>A Nigerian state.</summary>
/// <param name="Id">Identifier to send as <c>stateId</c> when onboarding.</param>
/// <param name="Name">State name, e.g. "Lagos".</param>
/// <param name="Code">Two-letter state code, e.g. "LA".</param>
public sealed record StateResponse(int Id, string Name, string Code);

/// <summary>A Local Government Area.</summary>
/// <param name="Id">Identifier to send as <c>lgaId</c> when onboarding.</param>
/// <param name="Name">LGA name, e.g. "Ikeja".</param>
public sealed record LgaResponse(int Id, string Name);

/// <summary>A state together with all of its LGAs.</summary>
public sealed record StateWithLgas(int Id, string Name, string Code, IReadOnlyList<LgaResponse> Lgas);

/// <summary>Id and display name of a referenced location.</summary>
public sealed record LocationReference(int Id, string Name);

/// <summary>A validated state + LGA pair.</summary>
public sealed record Residence(LocationReference State, LocationReference Lga);
