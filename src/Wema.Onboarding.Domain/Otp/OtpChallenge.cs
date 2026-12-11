using System.Security.Cryptography;
using Wema.Onboarding.Domain.Customers;

namespace Wema.Onboarding.Domain.Otp;

/// <summary>
/// One OTP sent to a customer's phone. Only a keyed hash of the code is stored, never the code itself.
/// The challenge is single-use, expires, and locks after too many wrong attempts.
/// It also holds a hash of the verification token returned to whoever requested this OTP, so the code
/// can only complete the onboarding details that were submitted together with it.
/// </summary>
public sealed class OtpChallenge
{
    private OtpChallenge()
    {
    }

    private OtpChallenge(
        Customer customer,
        byte[] codeHash,
        byte[] verificationTokenHash,
        DateTimeOffset now,
        TimeSpan lifetime,
        int maxAttempts)
    {
        Customer = customer;
        CustomerId = customer.Id;
        CodeHash = codeHash;
        VerificationTokenHash = verificationTokenHash;
        CreatedAt = now;
        ExpiresAt = now.Add(lifetime);
        MaxAttempts = maxAttempts;
        Status = OtpChallengeStatus.Active;
    }

    public Guid Id { get; private set; }

    public Guid CustomerId { get; private set; }

    public Customer? Customer { get; private set; }

    public byte[] CodeHash { get; private set; } = [];

    public byte[] VerificationTokenHash { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? VerifiedAt { get; private set; }

    public int FailedAttempts { get; private set; }

    public int MaxAttempts { get; private set; }

    public OtpChallengeStatus Status { get; private set; }

    /// <summary>Optimistic concurrency token; stops parallel guesses from racing past the attempt limit.</summary>
    public byte[] RowVersion { get; private set; } = [];

    public int RemainingAttempts => Math.Max(0, MaxAttempts - FailedAttempts);

    public static OtpChallenge Issue(
        Customer customer,
        byte[] codeHash,
        byte[] verificationTokenHash,
        DateTimeOffset now,
        TimeSpan lifetime,
        int maxAttempts)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(codeHash);
        ArgumentNullException.ThrowIfNull(verificationTokenHash);
        if (codeHash.Length == 0)
        {
            throw new ArgumentException("OTP hash cannot be empty.", nameof(codeHash));
        }

        if (verificationTokenHash.Length == 0)
        {
            throw new ArgumentException("Verification token hash cannot be empty.", nameof(verificationTokenHash));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        return new OtpChallenge(customer, codeHash, verificationTokenHash, now, lifetime, maxAttempts);
    }

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public bool IsIssuedFor(ReadOnlySpan<byte> verificationTokenHash) =>
        CryptographicOperations.FixedTimeEquals(verificationTokenHash, VerificationTokenHash);

    public OtpVerificationResult Verify(ReadOnlySpan<byte> candidateHash, DateTimeOffset now)
    {
        switch (Status)
        {
            case OtpChallengeStatus.Locked:
                return OtpVerificationResult.Locked;
            case not OtpChallengeStatus.Active:
                return OtpVerificationResult.NotActive;
        }

        if (IsExpired(now))
        {
            Status = OtpChallengeStatus.Expired;
            return OtpVerificationResult.Expired;
        }

        // Constant-time comparison so response timing reveals nothing about the code.
        if (!CryptographicOperations.FixedTimeEquals(candidateHash, CodeHash))
        {
            FailedAttempts++;
            if (FailedAttempts >= MaxAttempts)
            {
                Status = OtpChallengeStatus.Locked;
                return OtpVerificationResult.Locked;
            }

            return OtpVerificationResult.InvalidCode;
        }

        Status = OtpChallengeStatus.Verified;
        VerifiedAt = now;
        return OtpVerificationResult.Verified;
    }

    public void Supersede()
    {
        if (Status == OtpChallengeStatus.Active)
        {
            Status = OtpChallengeStatus.Superseded;
        }
    }
}
