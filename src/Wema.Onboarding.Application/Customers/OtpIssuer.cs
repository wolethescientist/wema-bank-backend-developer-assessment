using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Application.Customers;

public readonly record struct IssuedOtp(string Code, string VerificationToken, OtpChallenge Challenge);

public sealed class OtpIssuer(
    IOtpChallengeRepository challenges,
    IOtpGenerator generator,
    IOtpHasher hasher,
    IOptions<OtpOptions> options)
{
    private readonly OtpOptions _options = options.Value;

    public TimeSpan Lifetime => _options.Lifetime;

    public bool ExposeOtpInResponse => _options.ExposeOtpInResponse;

    public Task<OtpChallenge?> GetLatestAsync(Customer customer, CancellationToken cancellationToken) =>
        challenges.GetLatestForCustomerAsync(customer.Id, cancellationToken);

    public Result EnsureCooldownElapsed(OtpChallenge? latest, DateTimeOffset now)
    {
        if (latest is null)
        {
            return Result.Success();
        }

        var availableAt = ResendAvailableAt(latest);
        return now < availableAt ? OtpErrors.ResendTooSoon(availableAt - now) : Result.Success();
    }

    public IssuedOtp Issue(Customer customer, OtpChallenge? previous, DateTimeOffset now)
    {
        previous?.Supersede();

        var code = generator.Generate(_options.Length);
        var verificationToken = generator.GenerateVerificationToken();
        var challenge = OtpChallenge.Issue(
            customer, hasher.Hash(code), hasher.Hash(verificationToken), now, _options.Lifetime, _options.MaxAttempts);
        challenges.Add(challenge);

        return new IssuedOtp(code, verificationToken, challenge);
    }

    public bool IsIssuedFor(OtpChallenge challenge, string verificationToken) =>
        challenge.IsIssuedFor(hasher.Hash(verificationToken));

    public OtpVerificationResult Verify(OtpChallenge challenge, string code, DateTimeOffset now) =>
        challenge.Verify(hasher.Hash(code), now);

    public DateTimeOffset ResendAvailableAt(OtpChallenge challenge) => challenge.CreatedAt + _options.ResendCooldown;
}
