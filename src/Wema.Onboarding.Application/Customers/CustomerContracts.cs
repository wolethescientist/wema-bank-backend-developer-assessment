using System.Text.Json.Serialization;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;

namespace Wema.Onboarding.Application.Customers;

/// <summary>Details captured to start onboarding.</summary>
public sealed record OnboardCustomerRequest
{
    /// <summary>Nigerian mobile number in local (080…), international (234…) or E.164 (+234…) format.</summary>
    /// <example>08031234567</example>
    public string PhoneNumber { get; init; } = string.Empty;

    /// <summary>Email address.</summary>
    /// <example>ada.obi@example.com</example>
    public string Email { get; init; } = string.Empty;

    /// <summary>8–128 characters with at least one uppercase letter, lowercase letter, digit and symbol.</summary>
    /// <example>Str0ng!Passw0rd</example>
    public string Password { get; init; } = string.Empty;

    /// <summary>State of residence, from <c>GET /api/v1/states</c>.</summary>
    /// <example>25</example>
    public int StateId { get; init; }

    /// <summary>LGA, from <c>GET /api/v1/states/{stateId}/lgas</c>. Must belong to <see cref="StateId"/>.</summary>
    /// <example>516</example>
    public int LgaId { get; init; }
}

/// <summary>Confirms the phone number with the OTP that was sent to it.</summary>
public sealed record VerifyOtpRequest
{
    /// <summary>The phone number used to start onboarding (any accepted format).</summary>
    /// <example>08031234567</example>
    public string PhoneNumber { get; init; } = string.Empty;

    /// <summary>The <c>verificationToken</c> from the latest onboarding or resend-otp response.</summary>
    /// <example>q3Vb0m8Zr1yKxW4tN6cD2hJ9pL5sE7aG0fU3iO8kR1w</example>
    public string VerificationToken { get; init; } = string.Empty;

    /// <summary>The numeric code sent by SMS.</summary>
    /// <example>482913</example>
    public string Otp { get; init; } = string.Empty;
}

/// <summary>Requests a new OTP for a pending onboarding.</summary>
public sealed record ResendOtpRequest
{
    /// <summary>The phone number used to start onboarding (any accepted format).</summary>
    /// <example>08031234567</example>
    public string PhoneNumber { get; init; } = string.Empty;

    /// <summary>The <c>verificationToken</c> from the latest onboarding or resend-otp response.</summary>
    /// <example>q3Vb0m8Zr1yKxW4tN6cD2hJ9pL5sE7aG0fU3iO8kR1w</example>
    public string VerificationToken { get; init; } = string.Empty;
}

/// <summary>Returned when an OTP has been sent and onboarding is waiting for verification.</summary>
/// <param name="CustomerId">Identifier of the pending customer.</param>
/// <param name="VerificationToken">
/// Secret reference for this OTP. Send it back with <c>verify-otp</c> and <c>resend-otp</c>; it stops working
/// when a newer OTP is issued, so a code can only confirm the details that were submitted with it.
/// </param>
/// <param name="PhoneNumber">Masked phone number the OTP was sent to.</param>
/// <param name="Status">Always <c>PendingVerification</c> at this stage.</param>
/// <param name="OtpExpiresAt">When the OTP stops being valid (UTC).</param>
/// <param name="ResendAvailableAt">Earliest time a new OTP can be requested (UTC).</param>
public sealed record OtpDispatchResponse(
    Guid CustomerId,
    string VerificationToken,
    string PhoneNumber,
    CustomerStatus Status,
    DateTimeOffset OtpExpiresAt,
    DateTimeOffset ResendAvailableAt)
{
    /// <summary>
    /// The OTP itself. Only present when <c>Otp:ExposeOtpInResponse</c> is enabled, which is
    /// allowed in the Development environment only, so the flow can be tested without an SMS provider.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DevelopmentOtp { get; init; }
}

/// <summary>An onboarded customer. The password hash is never exposed.</summary>
public sealed record CustomerResponse(
    Guid Id,
    string PhoneNumber,
    string Email,
    LocationReference State,
    LocationReference Lga,
    CustomerStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? OnboardedAt);
