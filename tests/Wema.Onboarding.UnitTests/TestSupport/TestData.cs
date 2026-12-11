using System.Security.Cryptography;
using System.Text;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Locations;

namespace Wema.Onboarding.UnitTests.TestSupport;

internal static class TestData
{
    public const int AbiaId = 1;
    public const int AbaNorthId = 1;
    public const int LagosId = 25;
    public const int IkejaId = 516;
    public const int SurulereId = 525;

    public const string ValidPassword = "Str0ng!Passw0rd";

    public static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A small catalog with the same IDs as the real seed data.</summary>
    public static LocationCatalog Catalog { get; } = new(
    [
        new StateWithLgas(AbiaId, "Abia", "AB", [new LgaResponse(AbaNorthId, "Aba North")]),
        new StateWithLgas(LagosId, "Lagos", "LA", [new LgaResponse(IkejaId, "Ikeja"), new LgaResponse(SurulereId, "Surulere")]),
    ]);
}

/// <summary>Deterministic stand-in for the HMAC hasher.</summary>
internal sealed class Sha256OtpHasher : IOtpHasher
{
    public byte[] Hash(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));
}
