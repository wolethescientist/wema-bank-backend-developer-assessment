using Microsoft.Extensions.Caching.Hybrid;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;

namespace Wema.Onboarding.Application.Locations;

public interface ILocationService
{
    Task<LocationCatalog> GetCatalogAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<StateResponse>> GetStatesAsync(CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<LgaResponse>>> GetLgasAsync(int stateId, CancellationToken cancellationToken);
}

/// <summary>
/// Serves state/LGA reference data from a cached <see cref="LocationCatalog"/>.
/// The data is static, so it is read from the database once and then kept in memory;
/// <see cref="HybridCache"/> makes sure concurrent cache misses trigger only one database query.
/// </summary>
public sealed class LocationService(ILocationRepository repository, HybridCache cache) : ILocationService
{
    internal const string CacheKey = "locations:catalog:v1";

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromHours(24),
        LocalCacheExpiration = TimeSpan.FromHours(24),
    };

    public async Task<LocationCatalog> GetCatalogAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(
            CacheKey,
            repository,
            static async (repo, ct) => new LocationCatalog(await repo.GetStatesWithLgasAsync(ct)),
            CacheOptions,
            cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<StateResponse>> GetStatesAsync(CancellationToken cancellationToken) =>
        (await GetCatalogAsync(cancellationToken)).StateSummaries;

    public async Task<Result<IReadOnlyList<LgaResponse>>> GetLgasAsync(int stateId, CancellationToken cancellationToken)
    {
        var catalog = await GetCatalogAsync(cancellationToken);
        return catalog.TryGetState(stateId, out var state)
            ? Result<IReadOnlyList<LgaResponse>>.Success(state.Lgas)
            : LocationErrors.StateNotFoundResource(stateId);
    }
}
