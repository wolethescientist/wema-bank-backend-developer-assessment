using Microsoft.Extensions.Logging;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Domain.Customers;

namespace Wema.Onboarding.Infrastructure.Messaging;

/// <summary>
/// Mock SMS gateway: "sends" the OTP by writing it to the application log, as the brief allows.
/// A real provider would implement <see cref="IOtpSender"/> and replace this one registration.
/// </summary>
internal sealed partial class LoggingOtpSender(ILogger<LoggingOtpSender> logger) : IOtpSender
{
    public Task SendAsync(string phoneNumber, string code, TimeSpan validFor, CancellationToken cancellationToken)
    {
        LogSimulatedSms(logger, NigerianPhoneNumber.Mask(phoneNumber), code, Describe(validFor));
        return Task.CompletedTask;
    }

    private static string Describe(TimeSpan validFor) => validFor.TotalMinutes switch
    {
        1 => "1 minute",
        > 1 when validFor.Seconds == 0 => $"{(int)validFor.TotalMinutes} minutes",
        _ => $"{(int)Math.Ceiling(validFor.TotalSeconds)} seconds",
    };

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "[MOCK SMS] To {MaskedPhone}: Your Wema Bank onboarding code is {Code}. It expires in {ExpiresIn}.")]
    private static partial void LogSimulatedSms(ILogger logger, string maskedPhone, string code, string expiresIn);
}
