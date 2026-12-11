namespace Wema.Onboarding.Domain.Otp;

public enum OtpChallengeStatus
{
    Active = 1,

    Verified = 2,

    Superseded = 3,

    Expired = 4,

    Locked = 5,
}
