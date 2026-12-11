using Wema.Onboarding.Application.Banks;

namespace Wema.Onboarding.Application.Abstractions;

public interface IPasswordHasher
{
    string Hash(string password);
}

public interface IOtpGenerator
{
    /// <summary>Creates a numeric code of the given length from a cryptographically secure source.</summary>
    string Generate(int length);
}

public interface IOtpHasher
{
    /// <summary>Keyed hash of an OTP, so a leaked database does not reveal live codes.</summary>
    byte[] Hash(string code);
}

/// <summary>Delivers an OTP to a phone. Swappable for a real SMS provider (strategy pattern).</summary>
public interface IOtpSender
{
    Task SendAsync(string phoneNumber, string code, TimeSpan validFor, CancellationToken cancellationToken);
}

/// <summary>Client for the upstream ALAT bank directory.</summary>
public interface IBankDirectoryClient
{
    /// <exception cref="BankDirectoryUnavailableException">The upstream API failed or returned an error.</exception>
    Task<IReadOnlyList<BankResponse>> GetBanksAsync(CancellationToken cancellationToken);
}

public sealed class BankDirectoryUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
