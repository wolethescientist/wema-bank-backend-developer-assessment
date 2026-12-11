using System.ComponentModel.DataAnnotations;

namespace Wema.Onboarding.Application.Customers;

public sealed class OtpOptions
{
    public const string SectionName = "Otp";

    /// <summary>Number of digits in a code.</summary>
    [Range(4, 10)]
    public int Length { get; set; } = 6;

    /// <summary>How long a code stays valid.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "00:30:00")]
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Wrong attempts allowed before the code is locked.</summary>
    [Range(1, 10)]
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Minimum gap between two OTPs for the same customer (stops SMS flooding).</summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:10:00")]
    public TimeSpan ResendCooldown { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Echo the OTP in API responses. Development only; startup fails if enabled elsewhere.</summary>
    public bool ExposeOtpInResponse { get; set; }
}

public sealed class OnboardingOptions
{
    public const string SectionName = "Onboarding";

    /// <summary>
    /// After this long without verification, a pending registration is treated as abandoned and
    /// its email address can be claimed by a new registration.
    /// </summary>
    [Range(typeof(TimeSpan), "00:05:00", "30.00:00:00")]
    public TimeSpan PendingRegistrationTtl { get; set; } = TimeSpan.FromHours(24);
}
