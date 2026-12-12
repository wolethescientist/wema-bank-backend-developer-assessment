using Wema.Onboarding.Domain.Customers;

namespace Wema.Onboarding.UnitTests.Domain;

public sealed class NigerianPhoneNumberTests
{
    [Theory]
    [InlineData("08031234567", "+2348031234567")]
    [InlineData("2348031234567", "+2348031234567")]
    [InlineData("+2348031234567", "+2348031234567")]
    [InlineData("+234 803 123 4567", "+2348031234567")]
    [InlineData("0803-123-4567", "+2348031234567")]
    [InlineData("(0803) 123.4567", "+2348031234567")]
    [InlineData("07012345678", "+2347012345678")]
    [InlineData("09012345678", "+2349012345678")]
    [InlineData("09112345678", "+2349112345678")]
    [InlineData("08112345678", "+2348112345678")]
    public void TryNormalize_AcceptsLocalInternationalAndE164Formats(string input, string expected)
    {
        NigerianPhoneNumber.TryNormalize(input, out var e164).ShouldBeTrue();
        e164.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0803123456")] // too short
    [InlineData("080312345678")] // too long
    [InlineData("08231234567")] // 082 is not a mobile range
    [InlineData("06031234567")] // 06x is not a mobile range
    [InlineData("07112345678")] // 071 is not a mobile range
    [InlineData("+2347112345678")]
    [InlineData("+14155552671")] // not Nigerian
    [InlineData("+23408031234567")] // trunk zero after country code
    [InlineData("0803123456a")]
    [InlineData("0803+1234567")] // '+' only allowed at the start
    [InlineData("080312345678901234567890123456789")] // absurdly long input
    public void TryNormalize_RejectsInvalidNumbers(string? input)
    {
        NigerianPhoneNumber.TryNormalize(input, out var e164).ShouldBeFalse();
        e164.ShouldBeNull();
    }

    [Fact]
    public void Mask_HidesTheMiddleDigits()
    {
        NigerianPhoneNumber.Mask("+2348031234567").ShouldBe("+234803****567");
    }
}
