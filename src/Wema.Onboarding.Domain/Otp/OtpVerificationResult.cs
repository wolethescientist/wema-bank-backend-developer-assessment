namespace Wema.Onboarding.Domain.Otp;

public enum OtpVerificationResult
{
    Verified = 1,
    InvalidCode = 2,
    Expired = 3,
    Locked = 4,
    NotActive = 5,
}
