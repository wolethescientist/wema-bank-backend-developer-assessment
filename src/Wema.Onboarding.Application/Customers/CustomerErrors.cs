using Wema.Onboarding.Application.Common;

namespace Wema.Onboarding.Application.Customers;

public static class CustomerErrors
{
    public static readonly Error InvalidPhoneNumber = Error.Validation(
        "customer.invalid_phone_number",
        "Phone number must be a valid Nigerian mobile number, e.g. 08031234567 or +2348031234567.",
        "phoneNumber");

    public static readonly Error PhoneAlreadyRegistered = new(
        "customer.phone_already_registered",
        "A customer with this phone number has already been onboarded.",
        ErrorType.Conflict);

    public static readonly Error EmailAlreadyRegistered = new(
        "customer.email_already_registered",
        "A customer with this email address has already been onboarded.",
        ErrorType.Conflict);

    public static readonly Error EmailPendingVerification = new(
        "customer.email_pending_verification",
        "This email address is in use by another registration that is awaiting OTP verification.",
        ErrorType.Conflict);

    public static readonly Error RegistrationConflict = new(
        "customer.registration_conflict",
        "Another registration with this phone number or email was created at the same time. Please try again.",
        ErrorType.Conflict);

    public static readonly Error ConcurrentUpdate = new(
        "request.concurrent_update",
        "This onboarding was updated by another request at the same time. Please try again.",
        ErrorType.Conflict);

    public static readonly Error OnboardingNotFound = new(
        "onboarding.not_found",
        "No pending onboarding was found for this phone number.",
        ErrorType.NotFound);

    public static readonly Error OnboardingAlreadyCompleted = new(
        "onboarding.already_completed",
        "Onboarding for this phone number has already been completed.",
        ErrorType.Conflict);

    public static Error CustomerNotFound(Guid id) => new(
        "customer.not_found",
        $"No onboarded customer exists with id {id}.",
        ErrorType.NotFound);
}

public static class OtpErrors
{
    public static Error Invalid(int remainingAttempts) => Error.Validation(
        "otp.invalid",
        $"The OTP is incorrect. {remainingAttempts} attempt(s) remaining.",
        "otp");

    public static readonly Error Expired = Error.Validation(
        "otp.expired",
        "The OTP has expired. Please request a new one.",
        "otp");

    public static readonly Error Locked = Error.Validation(
        "otp.locked",
        "Too many incorrect attempts. Please request a new OTP.",
        "otp");

    public static readonly Error NotActive = Error.Validation(
        "otp.not_active",
        "There is no active OTP for this onboarding. Please request a new one.",
        "otp");

    public static readonly Error VerificationTokenMismatch = Error.Validation(
        "otp.verification_token_mismatch",
        "This verification token does not belong to the latest OTP for this phone number. "
        + "Use the token from your most recent onboarding or resend-otp response, or start onboarding again.",
        "verificationToken");

    public static Error ResendTooSoon(TimeSpan retryAfter) => new(
        "otp.resend_too_soon",
        $"A new OTP can be requested in {Math.Ceiling(retryAfter.TotalSeconds)} second(s).",
        ErrorType.TooManyRequests)
    {
        RetryAfter = retryAfter,
    };
}
