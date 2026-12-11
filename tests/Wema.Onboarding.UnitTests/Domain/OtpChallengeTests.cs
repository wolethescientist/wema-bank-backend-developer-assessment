using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;
using Wema.Onboarding.UnitTests.TestSupport;

namespace Wema.Onboarding.UnitTests.Domain;

public sealed class OtpChallengeTests
{
    private static readonly Sha256OtpHasher Hasher = new();
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private static OtpChallenge NewChallenge(string code = "123456", int maxAttempts = 3)
    {
        var customer = Customer.Register("+2348031234567", "ada@example.com", "hash", 25, 516, TestData.Now);
        return OtpChallenge.Issue(customer, Hasher.Hash(code), Hasher.Hash("token"), TestData.Now, Lifetime, maxAttempts);
    }

    [Fact]
    public void IsIssuedFor_MatchesOnlyTheTokenItWasIssuedWith()
    {
        var challenge = NewChallenge();

        challenge.IsIssuedFor(Hasher.Hash("token")).ShouldBeTrue();
        challenge.IsIssuedFor(Hasher.Hash("another-token")).ShouldBeFalse();
    }

    [Fact]
    public void Issue_SetsExpiryFromLifetime()
    {
        var challenge = NewChallenge();

        challenge.Status.ShouldBe(OtpChallengeStatus.Active);
        challenge.ExpiresAt.ShouldBe(TestData.Now + Lifetime);
        challenge.RemainingAttempts.ShouldBe(3);
    }

    [Fact]
    public void Verify_WithCorrectCode_Succeeds()
    {
        var challenge = NewChallenge();
        var at = TestData.Now.AddMinutes(1);

        challenge.Verify(Hasher.Hash("123456"), at).ShouldBe(OtpVerificationResult.Verified);

        challenge.Status.ShouldBe(OtpChallengeStatus.Verified);
        challenge.VerifiedAt.ShouldBe(at);
    }

    [Fact]
    public void Verify_IsSingleUse()
    {
        var challenge = NewChallenge();
        challenge.Verify(Hasher.Hash("123456"), TestData.Now);

        challenge.Verify(Hasher.Hash("123456"), TestData.Now).ShouldBe(OtpVerificationResult.NotActive);
    }

    [Fact]
    public void Verify_WithWrongCode_CountsTheAttempt()
    {
        var challenge = NewChallenge();

        challenge.Verify(Hasher.Hash("000000"), TestData.Now).ShouldBe(OtpVerificationResult.InvalidCode);

        challenge.FailedAttempts.ShouldBe(1);
        challenge.RemainingAttempts.ShouldBe(2);
        challenge.Status.ShouldBe(OtpChallengeStatus.Active);
    }

    [Fact]
    public void Verify_LocksAfterMaxAttempts_AndThenRejectsEvenTheCorrectCode()
    {
        var challenge = NewChallenge(maxAttempts: 3);

        challenge.Verify(Hasher.Hash("000000"), TestData.Now).ShouldBe(OtpVerificationResult.InvalidCode);
        challenge.Verify(Hasher.Hash("111111"), TestData.Now).ShouldBe(OtpVerificationResult.InvalidCode);
        challenge.Verify(Hasher.Hash("222222"), TestData.Now).ShouldBe(OtpVerificationResult.Locked);

        challenge.Status.ShouldBe(OtpChallengeStatus.Locked);
        challenge.Verify(Hasher.Hash("123456"), TestData.Now).ShouldBe(OtpVerificationResult.Locked);
    }

    [Fact]
    public void Verify_AtOrAfterExpiry_Expires_EvenWithTheCorrectCode()
    {
        var challenge = NewChallenge();

        challenge.Verify(Hasher.Hash("123456"), TestData.Now + Lifetime).ShouldBe(OtpVerificationResult.Expired);

        challenge.Status.ShouldBe(OtpChallengeStatus.Expired);
    }

    [Fact]
    public void Verify_JustBeforeExpiry_Succeeds()
    {
        var challenge = NewChallenge();

        challenge.Verify(Hasher.Hash("123456"), TestData.Now + Lifetime - TimeSpan.FromMilliseconds(1))
            .ShouldBe(OtpVerificationResult.Verified);
    }

    [Fact]
    public void Supersede_RetiresAnActiveChallenge()
    {
        var challenge = NewChallenge();

        challenge.Supersede();

        challenge.Status.ShouldBe(OtpChallengeStatus.Superseded);
        challenge.Verify(Hasher.Hash("123456"), TestData.Now).ShouldBe(OtpVerificationResult.NotActive);
    }

    [Fact]
    public void Supersede_DoesNotChangeAVerifiedChallenge()
    {
        var challenge = NewChallenge();
        challenge.Verify(Hasher.Hash("123456"), TestData.Now);

        challenge.Supersede();

        challenge.Status.ShouldBe(OtpChallengeStatus.Verified);
    }

    [Fact]
    public void Issue_RejectsInvalidArguments()
    {
        var customer = Customer.Register("+2348031234567", "ada@example.com", "hash", 25, 516, TestData.Now);

        Should.Throw<ArgumentException>(() => OtpChallenge.Issue(customer, [], [1], TestData.Now, Lifetime, 3));
        Should.Throw<ArgumentException>(() => OtpChallenge.Issue(customer, [1], [], TestData.Now, Lifetime, 3));
        Should.Throw<ArgumentOutOfRangeException>(() => OtpChallenge.Issue(customer, [1], [1], TestData.Now, TimeSpan.Zero, 3));
        Should.Throw<ArgumentOutOfRangeException>(() => OtpChallenge.Issue(customer, [1], [1], TestData.Now, Lifetime, 0));
    }
}
