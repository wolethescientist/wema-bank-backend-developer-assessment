using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Banks;

namespace Wema.Onboarding.UnitTests.Application;

public sealed class BankServiceTests
{
    private static readonly IReadOnlyList<BankResponse> Banks =
    [
        new("WEMA BANK", "035", "https://example.com/035.png"),
        new("ACCESS BANK", "044", null),
    ];

    private readonly IBankDirectoryClient _client = Substitute.For<IBankDirectoryClient>();
    private readonly HybridCache _cache = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();

    private readonly LastKnownBankList _lastKnown = new();

    private BankService CreateSut(HybridCache? cache = null) => new(
        _client,
        cache ?? _cache,
        _lastKnown,
        Options.Create(new BankDirectoryOptions { CacheDuration = TimeSpan.FromHours(1) }),
        NullLogger<BankService>.Instance);

    private static HybridCache NewCache() =>
        new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();

    [Fact]
    public async Task GetBanks_WhenUpstreamFailsAfterAnEarlierSuccess_ServesTheLastKnownList()
    {
        var ct = TestContext.Current.CancellationToken;
        _client.GetBanksAsync(Arg.Any<CancellationToken>()).Returns(Banks);
        await CreateSut().GetBanksAsync(ct);

        // An empty cache, as if the hour has passed and we have to ask ALAT again.
        _client.GetBanksAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<BankResponse>>(new BankDirectoryUnavailableException("down")));
        var sut = CreateSut(NewCache());
        _client.ClearReceivedCalls();

        var duringOutage = await sut.GetBanksAsync(ct);
        var nextRequest = await sut.GetBanksAsync(ct);

        duringOutage.IsSuccess.ShouldBeTrue();
        duringOutage.Value.ShouldBe(Banks);
        nextRequest.Value.ShouldBe(Banks);
        await _client.Received(1).GetBanksAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBanks_ReturnsTheUpstreamList()
    {
        _client.GetBanksAsync(Arg.Any<CancellationToken>()).Returns(Banks);

        var result = await CreateSut().GetBanksAsync(TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(Banks);
    }

    [Fact]
    public async Task GetBanks_CallsUpstreamOnce_ThenServesTheSameCachedInstance()
    {
        _client.GetBanksAsync(Arg.Any<CancellationToken>()).Returns(Banks);
        var sut = CreateSut();

        var first = await sut.GetBanksAsync(TestContext.Current.CancellationToken);
        var second = await sut.GetBanksAsync(TestContext.Current.CancellationToken);

        await _client.Received(1).GetBanksAsync(Arg.Any<CancellationToken>());
        second.Value.ShouldBeSameAs(first.Value);
    }

    [Fact]
    public async Task GetBanks_ConcurrentCacheMisses_ShareOneUpstreamCall()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<BankResponse>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.GetBanksAsync(Arg.Any<CancellationToken>()).Returns(gate.Task);
        var sut = CreateSut();

        var calls = Enumerable.Range(0, 10).Select(_ => sut.GetBanksAsync(TestContext.Current.CancellationToken)).ToArray();
        gate.SetResult(Banks);
        var results = await Task.WhenAll(calls);

        results.ShouldAllBe(r => r.IsSuccess);
        await _client.Received(1).GetBanksAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBanks_WhenUpstreamFails_ReturnsServiceUnavailable_AndDoesNotCacheTheFailure()
    {
        _client.GetBanksAsync(Arg.Any<CancellationToken>()).Returns(
            _ => throw new BankDirectoryUnavailableException("down"),
            _ => Task.FromResult(Banks));
        var sut = CreateSut();

        var failed = await sut.GetBanksAsync(TestContext.Current.CancellationToken);
        var recovered = await sut.GetBanksAsync(TestContext.Current.CancellationToken);

        failed.Error.ShouldBe(BankErrors.DirectoryUnavailable);
        recovered.IsSuccess.ShouldBeTrue();
        await _client.Received(2).GetBanksAsync(Arg.Any<CancellationToken>());
    }
}
