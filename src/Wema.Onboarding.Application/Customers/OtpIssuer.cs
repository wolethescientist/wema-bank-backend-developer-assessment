using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Application.Customers;

/// <summary>A freshly issued OTP: the plain code (to send) and its persisted challenge.</summary>
public readonly record struct IssuedOtp(string Code, OtpChallenge Challenge);

/// <summary>Issues and checks OTP challenges, applying the configured length, lifetime, attempts and cooldown.</summary>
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

    /// <summary>Fails if the previous OTP was sent less than the cooldown ago.</summary>
    public Result EnsureCooldownElapsed(OtpChallenge? latest, DateTimeOffset now)
    {
        if (latest is null)
        {
            return Result.Success();
        }

        var availableAt = ResendAvailableAt(latest);
        return now < availableAt ? OtpErrors.ResendTooSoon(availableAt - now) : Result.Success();
    }

    /// <summary>Retires <paramref name="previous"/> (if any) and creates a new challenge.</summary>
    public IssuedOtp Issue(Customer customer, OtpChallenge? previous, DateTimeOffset now)
    {
        previous?.Supersede();

        var code = generator.Generate(_options.Length);
        var challenge = OtpChallenge.Issue(customer, hasher.Hash(code), now, _options.Lifetime, _options.MaxAttempts);
        challenges.Add(challenge);

        return new IssuedOtp(code, challenge);
    }

    public OtpVerificationResult Verify(OtpChallenge challenge, string code, DateTimeOffset now) =>
        challenge.Verify(hasher.Hash(code), now);

    public DateTimeOffset ResendAvailableAt(OtpChallenge challenge) => challenge.CreatedAt + _options.ResendCooldown;
}
