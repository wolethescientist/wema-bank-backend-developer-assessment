using System.Text.Json;

namespace Wema.Onboarding.Infrastructure.Persistence.Seed;

/// <summary>
/// The 36 states, the FCT and all 774 LGAs, loaded from an embedded JSON file.
/// Source: github.com/xosasx/nigerian-local-government-areas (MIT), cross-checked against
/// the official per-state LGA counts. IDs are fixed so they stay stable across migrations.
/// </summary>
internal static class LocationSeedData
{
    private const string ResourceName = "Wema.Onboarding.Seed.nigeria-states-lgas.json";

    private static readonly Lazy<IReadOnlyList<SeedState>> LazyStates = new(Load);

    public static IReadOnlyList<SeedState> States => LazyStates.Value;

    private static IReadOnlyList<SeedState> Load()
    {
        using var stream = typeof(LocationSeedData).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' was not found.");

        return JsonSerializer.Deserialize<List<SeedState>>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Location seed data is empty.");
    }

    internal sealed record SeedState(int Id, string Code, string Name, IReadOnlyList<SeedLga> Lgas);

    internal sealed record SeedLga(int Id, string Name);
}
