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

/// <summary>
/// Keeps a copy of the last bank list we got from ALAT. If ALAT goes down later, we can still
/// answer with this copy instead of an error.
/// </summary>
public sealed class LastKnownBankList
{
    private BankDirectorySnapshot? _snapshot;

    public BankDirectorySnapshot? Snapshot => Volatile.Read(ref _snapshot);

    public void Remember(BankDirectorySnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);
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
        "ALAT's GetAllBanks endpoint is temporarily unavailable, so the bank list could not be loaded. Please try again shortly.",
        ErrorType.ServiceUnavailable);
}

public interface IBankService
{
    Task<Result<IReadOnlyList<BankResponse>>> GetBanksAsync(CancellationToken cancellationToken);
}

public sealed partial class BankService(
    IBankDirectoryClient client,
    HybridCache cache,
    LastKnownBankList lastKnown,
    IOptions<BankDirectoryOptions> options,
    ILogger<BankService> logger) : IBankService
{
    internal const string CacheKey = "banks:all:v1";

    internal static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);

    private readonly HybridCacheEntryOptions _fallbackCacheOptions = new()
    {
        Expiration = RetryAfterFailure,
        LocalCacheExpiration = RetryAfterFailure,
    };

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
                (client, lastKnown),
                static async (state, ct) =>
                {
                    var fresh = new BankDirectorySnapshot(await state.client.GetBanksAsync(ct));
                    state.lastKnown.Remember(fresh);
                    return fresh;
                },
                _cacheOptions,
                cancellationToken: cancellationToken);

            return Result<IReadOnlyList<BankResponse>>.Success(snapshot.Banks);
        }
        catch (BankDirectoryUnavailableException ex)
        {
            if (lastKnown.Snapshot is not { } stale)
            {
                LogDirectoryUnavailable(logger, ex);
                return BankErrors.DirectoryUnavailable;
            }

            // ALAT is down, but we have an earlier list. Return that and hold on to it for a minute,
            // so callers don't all wait for ALAT to fail again. After that minute we ask ALAT again.
            LogServingLastKnownList(logger, ex);
            await cache.SetAsync(CacheKey, stale, _fallbackCacheOptions, cancellationToken: cancellationToken);
            return Result<IReadOnlyList<BankResponse>>.Success(stale.Banks);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Bank directory request failed and no earlier bank list is available")]
    private static partial void LogDirectoryUnavailable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bank directory request failed; serving the last bank list fetched successfully")]
    private static partial void LogServingLastKnownList(ILogger logger, Exception exception);
}
