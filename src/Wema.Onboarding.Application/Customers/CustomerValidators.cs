using FluentValidation;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Domain.Customers;

namespace Wema.Onboarding.Application.Customers;

internal static class CustomerRules
{
    public const string PhoneNumberMessage =
        "'Phone Number' must be a valid Nigerian mobile number, e.g. 08031234567 or +2348031234567.";

    public const int MaxVerificationTokenLength = 64;

    public static IRuleBuilderOptions<T, string> ValidVerificationToken<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(MaxVerificationTokenLength);

    public static IRuleBuilderOptions<T, string> ValidNigerianPhoneNumber<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(value => NigerianPhoneNumber.TryNormalize(value, out _))
            .WithMessage(PhoneNumberMessage);
}

public sealed class OnboardCustomerRequestValidator : AbstractValidator<OnboardCustomerRequest>
{
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;
    public const int MaxEmailLength = 254;

    public OnboardCustomerRequestValidator()
    {
        RuleFor(x => x.PhoneNumber).ValidNigerianPhoneNumber();

        RuleFor(x => x.Email)
            .NotEmpty()
            .MaximumLength(MaxEmailLength)
            .EmailAddress();

        RuleFor(x => x.Password)
            .NotEmpty()
            .Length(MinPasswordLength, MaxPasswordLength)
            .Matches("[A-Z]").WithMessage("'Password' must contain at least one uppercase letter.")
            .Matches("[a-z]").WithMessage("'Password' must contain at least one lowercase letter.")
            .Matches("[0-9]").WithMessage("'Password' must contain at least one digit.")
            .Matches("[^a-zA-Z0-9]").WithMessage("'Password' must contain at least one symbol.");

        RuleFor(x => x.StateId).GreaterThan(0);
        RuleFor(x => x.LgaId).GreaterThan(0);
    }
}

public sealed class VerifyOtpRequestValidator : AbstractValidator<VerifyOtpRequest>
{
    public VerifyOtpRequestValidator(IOptions<OtpOptions> options)
    {
        var length = options.Value.Length;

        RuleFor(x => x.PhoneNumber).ValidNigerianPhoneNumber();
        RuleFor(x => x.VerificationToken).ValidVerificationToken();

        // Stop at the first failure, so a null OTP is reported as empty instead of reaching the digit check.
        RuleFor(x => x.Otp)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Length(length)
            .Must(otp => otp.All(char.IsAsciiDigit))
            .WithMessage($"'Otp' must be a {length}-digit code.");
    }
}

public sealed class ResendOtpRequestValidator : AbstractValidator<ResendOtpRequest>
{
    public ResendOtpRequestValidator()
    {
        RuleFor(x => x.PhoneNumber).ValidNigerianPhoneNumber();
        RuleFor(x => x.VerificationToken).ValidVerificationToken();
    }
}
