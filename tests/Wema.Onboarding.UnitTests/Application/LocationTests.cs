using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.UnitTests.TestSupport;

namespace Wema.Onboarding.UnitTests.Application;

public sealed class LocationCatalogTests
{
    private readonly LocationCatalog _catalog = TestData.Catalog;

    [Fact]
    public void ResolveResidence_WhenLgaBelongsToState_ReturnsBothNames()
    {
        var result = _catalog.ResolveResidence(TestData.LagosId, TestData.SurulereId);

        result.IsSuccess.ShouldBeTrue();
        result.Value.State.ShouldBe(new LocationReference(TestData.LagosId, "Lagos"));
        result.Value.Lga.ShouldBe(new LocationReference(TestData.SurulereId, "Surulere"));
    }

    [Fact]
    public void ResolveResidence_WhenLgaBelongsToAnotherState_FailsOnLgaId()
    {
        var result = _catalog.ResolveResidence(TestData.AbiaId, TestData.IkejaId);

        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe("location.lga_not_in_state");
        result.Error.Message.ShouldBe("'Ikeja' is not an LGA in Abia State.");
        result.Error.FieldErrors!.Keys.ShouldBe(["lgaId"]);
    }

    [Fact]
    public void ResolveResidence_WithUnknownState_FailsOnStateId()
    {
        var result = _catalog.ResolveResidence(999, TestData.IkejaId);

        result.Error!.Code.ShouldBe("location.state_not_found");
        result.Error.FieldErrors!.Keys.ShouldBe(["stateId"]);
    }

    [Fact]
    public void ResolveResidence_WithUnknownLga_FailsOnLgaId()
    {
        var result = _catalog.ResolveResidence(TestData.LagosId, 999);

        result.Error!.Code.ShouldBe("location.lga_not_found");
    }

    [Fact]
    public void StateSummaries_ListEveryState()
    {
        _catalog.StateSummaries.Select(s => s.Name).ShouldBe(["Abia", "Lagos"]);
    }
}

public sealed class LocationServiceTests
{
    private readonly ILocationRepository _repository = Substitute.For<ILocationRepository>();
    private readonly HybridCache _cache = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();

    public LocationServiceTests()
    {
        _repository.GetStatesWithLgasAsync(Arg.Any<CancellationToken>()).Returns(TestData.Catalog.States);
    }

    [Fact]
    public async Task Catalog_IsLoadedFromTheDatabaseOnce_ThenServedFromCache()
    {
        var sut = new LocationService(_repository, _cache);

        var first = await sut.GetCatalogAsync(TestContext.Current.CancellationToken);
        var second = await sut.GetCatalogAsync(TestContext.Current.CancellationToken);
        await sut.GetStatesAsync(TestContext.Current.CancellationToken);

        await _repository.Received(1).GetStatesWithLgasAsync(Arg.Any<CancellationToken>());
        // Immutable cached object: the same instance is shared, not deserialised per call.
        second.ShouldBeSameAs(first);
    }

    [Fact]
    public async Task GetLgas_ForKnownState_ReturnsItsLgas()
    {
        var result = await new LocationService(_repository, _cache).GetLgasAsync(TestData.LagosId, TestContext.Current.CancellationToken);

        result.Value.Select(l => l.Name).ShouldBe(["Ikeja", "Surulere"]);
    }

    [Fact]
    public async Task GetLgas_ForUnknownState_ReturnsNotFound()
    {
        var result = await new LocationService(_repository, _cache).GetLgasAsync(404, TestContext.Current.CancellationToken);

        result.Error!.Type.ShouldBe(ErrorType.NotFound);
    }
}
