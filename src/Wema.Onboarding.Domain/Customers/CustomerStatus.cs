namespace Wema.Onboarding.Domain.Customers;

/// <summary>Lifecycle of a customer's onboarding.</summary>
public enum CustomerStatus
{
    /// <summary>Details captured; phone number not yet verified with an OTP.</summary>
    PendingVerification = 1,

    /// <summary>Phone number verified; onboarding is complete.</summary>
    Onboarded = 2,
}
