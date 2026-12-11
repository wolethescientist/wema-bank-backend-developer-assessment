using Wema.Onboarding.Application.Banks;

namespace Wema.Onboarding.Application.Abstractions;

public interface IPasswordHasher
{
    string Hash(string password);
}

public interface IOtpGenerator
{
    string Generate(int length);

    string GenerateVerificationToken();
}

public interface IOtpHasher
{
    /// <summary>Keyed hash of an OTP or verification token, so a leaked database does not reveal live values.</summary>
    byte[] Hash(string code);
}

/// <summary>Swap this registration for a real SMS provider.</summary>
public interface IOtpSender
{
    Task SendAsync(string phoneNumber, string code, TimeSpan validFor, CancellationToken cancellationToken);
}

public interface IBankDirectoryClient
{
    /// <exception cref="BankDirectoryUnavailableException">The upstream API failed or returned an error.</exception>
    Task<IReadOnlyList<BankResponse>> GetBanksAsync(CancellationToken cancellationToken);
}

public sealed class BankDirectoryUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
