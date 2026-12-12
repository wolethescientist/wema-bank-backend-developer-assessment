using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Infrastructure;
using Wema.Onboarding.Infrastructure.Persistence.Seed;
using Wema.Onboarding.Infrastructure.Security;

namespace Wema.Onboarding.UnitTests.Infrastructure;

public sealed class HmacOtpHasherTests
{
    private static HmacOtpHasher Create(string? key) =>
        new(Options.Create(new OtpSecurityOptions { HashingKey = key }), NullLogger<HmacOtpHasher>.Instance);

    [Fact]
    public void SameKeyAndCode_ProduceTheSame32ByteHash()
    {
        var hasher = Create(new string('k', 32));

        var first = hasher.Hash("123456");

        first.Length.ShouldBe(32);
        hasher.Hash("123456").ShouldBe(first);
        hasher.Hash("123457").ShouldNotBe(first);
    }

    [Fact]
    public void DifferentKeys_ProduceDifferentHashes()
    {
        Create(new string('a', 32)).Hash("123456").ShouldNotBe(Create(new string('b', 32)).Hash("123456"));
    }

    [Fact]
    public void WithoutAConfiguredKey_UsesARandomPerProcessKey()
    {
        Create(null).Hash("123456").ShouldNotBe(Create(null).Hash("123456"));
    }
}

public sealed class RandomOtpGeneratorTests
{
    [Fact]
    public void Generate_ReturnsDigitsOfTheRequestedLength()
    {
        var code = new RandomOtpGenerator().Generate(6);

        code.Length.ShouldBe(6);
        code.ShouldAllBe(c => char.IsAsciiDigit(c));
    }

    [Fact]
    public void Generate_IsNotPredictable()
    {
        var generator = new RandomOtpGenerator();

        var codes = Enumerable.Range(0, 200).Select(_ => generator.Generate(6)).ToHashSet();

        // 200 draws from a million values: collisions are possible but a handful at most.
        codes.Count.ShouldBeGreaterThan(190);
    }

    [Fact]
    public void Generate_RejectsTooShortCodes()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new RandomOtpGenerator().Generate(3));
    }

    [Fact]
    public void GenerateVerificationToken_IsUrlSafe_AndUnique()
    {
        var generator = new RandomOtpGenerator();

        var tokens = Enumerable.Range(0, 100).Select(_ => generator.GenerateVerificationToken()).ToList();

        tokens.ShouldAllBe(t => t.Length == 43 && t.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'));
        tokens.Distinct().Count().ShouldBe(100);
    }
}

public sealed class IdentityPasswordHasherTests
{
    [Fact]
    public void Hash_IsSaltedAndVerifiable()
    {
        var hasher = new IdentityPasswordHasher();

        var first = hasher.Hash("Str0ng!Passw0rd");
        var second = hasher.Hash("Str0ng!Passw0rd");

        first.ShouldNotContain("Str0ng!Passw0rd");
        second.ShouldNotBe(first); // random salt per hash
        new PasswordHasher<object>().VerifyHashedPassword(new object(), first, "Str0ng!Passw0rd")
            .ShouldBe(PasswordVerificationResult.Success);
        new PasswordHasher<object>().VerifyHashedPassword(new object(), first, "wrong")
            .ShouldBe(PasswordVerificationResult.Failed);
    }
}

public sealed class LocationSeedDataTests
{
    private static readonly IReadOnlyList<LocationSeedData.SeedState> States = LocationSeedData.States;

    [Fact]
    public void Contains36StatesPlusFct_And774Lgas()
    {
        States.Count.ShouldBe(37);
        States.Sum(s => s.Lgas.Count).ShouldBe(774);
    }

    [Theory]
    [InlineData("Kano", 44)]
    [InlineData("Katsina", 34)]
    [InlineData("Oyo", 33)]
    [InlineData("Akwa Ibom", 31)]
    [InlineData("Osun", 30)]
    [InlineData("Lagos", 20)]
    [InlineData("Bayelsa", 8)]
    [InlineData("Federal Capital Territory", 6)]
    public void StatesHaveTheirOfficialNumberOfLgas(string state, int expected)
    {
        States.Single(s => s.Name == state).Lgas.Count.ShouldBe(expected);
    }

    [Fact]
    public void IdsAreUnique_AndLgaNamesAreUniqueWithinAState()
    {
        States.Select(s => s.Id).ShouldBeUnique();
        States.Select(s => s.Code).ShouldBeUnique();
        States.SelectMany(s => s.Lgas).Select(l => l.Id).ShouldBeUnique();
        foreach (var state in States)
        {
            state.Lgas.Select(l => l.Name.ToUpperInvariant()).ShouldBeUnique();
        }
    }

    [Fact]
    public void LagosAndIkeja_HaveTheIdsUsedInTheApiExamples()
    {
        var lagos = States.Single(s => s.Name == "Lagos");

        lagos.Id.ShouldBe(25);
        lagos.Lgas.Single(l => l.Name == "Ikeja").Id.ShouldBe(516);
    }
}

public sealed class OtpHashingKeyStartupCheckTests
{
    private static OtpSecurityOptions Resolve(string? key, string environmentName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Otp:HashingKey"] = key })
            .Build();
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);

        using var provider = new ServiceCollection().AddInfrastructure(configuration, environment).BuildServiceProvider();
        return provider.GetRequiredService<IOptions<OtpSecurityOptions>>().Value;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("                                ")] // 32 spaces
    [InlineData("too-short")]
    public void OutsideDevelopment_AMissingBlankOrShortKey_FailsStartup(string? key) =>
        Should.Throw<OptionsValidationException>(() => Resolve(key, Environments.Production));

    [Fact]
    public void OutsideDevelopment_AKeyOfAtLeast32Characters_IsAccepted() =>
        Resolve(new string('k', 32), Environments.Production).HashingKey.ShouldBe(new string('k', 32));

    [Fact]
    public void InDevelopment_AMissingKey_IsAllowed() =>
        Resolve(null, Environments.Development).HashingKey.ShouldBeNull();
}
