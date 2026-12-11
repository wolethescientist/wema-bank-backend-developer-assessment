namespace Wema.Onboarding.Domain.Otp;

public enum OtpChallengeStatus
{
    /// <summary>Sent and waiting to be verified.</summary>
    Active = 1,

    /// <summary>Verified successfully; cannot be used again.</summary>
    Verified = 2,

    /// <summary>Replaced by a newer OTP (resend or re-registration).</summary>
    Superseded = 3,

    /// <summary>Not verified before its expiry time.</summary>
    Expired = 4,

    /// <summary>Too many wrong attempts; a new OTP must be requested.</summary>
    Locked = 5,
}
