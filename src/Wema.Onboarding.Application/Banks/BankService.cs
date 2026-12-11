using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;

namespace Wema.Onboarding.Application.Banks;

/// <summary>A bank from the ALAT bank directory.</summary>
/// <param name="BankName">Display name of the bank.</param>
/// <param name="BankCode">CBN/NIBSS bank code.</param>
/// <param name="BankLogo">URL of the bank's logo, when the directory provides one.</param>
public sealed record BankResponse(string BankName, string BankCode, string? BankLogo);

/// <summary>Cached copy of the bank list. Immutable, so the cache returns the same instance on every hit.</summary>
[ImmutableObject(true)]
public sealed class BankDirectorySnapshot(IReadOnlyList<BankResponse> banks)
{
    public IReadOnlyList<BankResponse> Banks { get; } = banks;
}

public sealed class BankDirectoryOptions
{
    public const string SectionName = "BankDirectory";

    /// <summary>How long the bank list is cached. The upstream call takes about a second and the list rarely changes.</summary>
    [Range(typeof(TimeSpan), "00:00:01", "1.00:00:00")]
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromHours(1);
}

public static class BankErrors
{
    public static readonly Error DirectoryUnavailable = new(
        "banks.directory_unavailable",
        "The bank directory is temporarily unavailable. Please try again shortly.",
        ErrorType.ServiceUnavailable);
}

public interface IBankService
{
    Task<Result<IReadOnlyList<BankResponse>>> GetBanksAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Exposes the upstream bank list through a cache. Failures are never cached, and concurrent
/// cache misses share a single upstream call (stampede protection from <see cref="HybridCache"/>).
/// </summary>
public sealed partial class BankService(
    IBankDirectoryClient client,
    HybridCache cache,
    IOptions<BankDirectoryOptions> options,
    ILogger<BankService> logger) : IBankService
{
    internal const string CacheKey = "banks:all:v1";

    private readonly HybridCacheEntryOptions _cacheOptions = new()
    {
        Expiration = options.Value.CacheDuration,
        LocalCacheExpiration = options.Value.CacheDuration,
    };

    public async Task<Result<IReadOnlyList<BankResponse>>> GetBanksAsync(CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await cache.GetOrCreateAsync(
                CacheKey,
                client,
                static async (c, ct) => new BankDirectorySnapshot(await c.GetBanksAsync(ct)),
                _cacheOptions,
                cancellationToken: cancellationToken);

            return Result<IReadOnlyList<BankResponse>>.Success(snapshot.Banks);
        }
        catch (BankDirectoryUnavailableException ex)
        {
            LogDirectoryUnavailable(logger, ex);
            return BankErrors.DirectoryUnavailable;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Bank directory request failed")]
    private static partial void LogDirectoryUnavailable(ILogger logger, Exception exception);
}
