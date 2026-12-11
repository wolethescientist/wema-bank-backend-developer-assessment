using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;

namespace Wema.Onboarding.Infrastructure.Security;

/// <summary>
/// ASP.NET Core Identity's hasher (PBKDF2 with HMAC-SHA512, 100,000 iterations, random salt)
/// used on its own, without the rest of Identity.
/// </summary>
internal sealed class IdentityPasswordHasher : Application.Abstractions.IPasswordHasher
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object User = new();

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        return Hasher.HashPassword(User, password);
    }
}

internal sealed class RandomOtpGenerator : IOtpGenerator
{
    private const string Digits = "0123456789";

    public string Generate(int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 4);
        return RandomNumberGenerator.GetString(Digits, length);
    }

    public string GenerateVerificationToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}

public sealed class OtpSecurityOptions
{
    public const string SectionName = "Otp";

    public const int MinimumKeyLength = 32;

    /// <summary>
    /// Secret key for HMAC-hashing OTPs. A 6-digit code has only a million possible values, so a plain
    /// hash could be reversed instantly; the key makes stored hashes useless without it.
    /// Required outside Development. Supply it from user-secrets or an environment variable.
    /// </summary>
    public string? HashingKey { get; set; }
}

internal sealed partial class HmacOtpHasher : IOtpHasher
{
    private readonly byte[] _key;

    public HmacOtpHasher(IOptions<OtpSecurityOptions> options, ILogger<HmacOtpHasher> logger)
    {
        var configuredKey = options.Value.HashingKey;
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            // Only reachable in Development (startup validation requires a key elsewhere).
            // OTPs issued before a restart simply stop verifying, which is harmless locally.
            _key = RandomNumberGenerator.GetBytes(32);
            LogEphemeralKey(logger);
        }
        else
        {
            _key = Encoding.UTF8.GetBytes(configuredKey);
        }
    }

    public byte[] Hash(string code)
    {
        ArgumentNullException.ThrowIfNull(code);

        Span<byte> input = stackalloc byte[Encoding.UTF8.GetMaxByteCount(code.Length)];
        var written = Encoding.UTF8.GetBytes(code, input);
        return HMACSHA256.HashData(_key, input[..written]);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Otp:HashingKey is not configured; using a random per-process key (Development only).")]
    private static partial void LogEphemeralKey(ILogger logger);
}
