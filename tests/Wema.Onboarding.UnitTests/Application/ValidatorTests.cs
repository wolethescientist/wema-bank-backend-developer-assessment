using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.UnitTests.TestSupport;

namespace Wema.Onboarding.UnitTests.Application;

public sealed class OnboardCustomerRequestValidatorTests
{
    private readonly OnboardCustomerRequestValidator _validator = new();

    private static OnboardCustomerRequest Valid() => new()
    {
        PhoneNumber = "08031234567",
        Email = "ada@example.com",
        Password = TestData.ValidPassword,
        StateId = TestData.LagosId,
        LgaId = TestData.IkejaId,
    };

    [Fact]
    public void ValidRequest_Passes()
    {
        _validator.Validate(Valid()).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("short1!A")] // exactly 8: valid boundary, asserted below
    public void Password_OfMinimumLength_Passes(string password)
    {
        _validator.Validate(Valid() with { Password = password }).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("", "Password")]
    [InlineData("Sh0rt!", "Password")] // too short
    [InlineData("alllowercase1!", "Password")] // no uppercase
    [InlineData("ALLUPPERCASE1!", "Password")] // no lowercase
    [InlineData("NoDigitsHere!", "Password")] // no digit
    [InlineData("NoSymbols123", "Password")] // no symbol
    public void WeakPasswords_AreRejected(string password, string property)
    {
        var result = _validator.Validate(Valid() with { Password = password });

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldAllBe(e => e.PropertyName == property);
    }

    [Fact]
    public void OverlongPassword_IsRejected()
    {
        var result = _validator.Validate(Valid() with { Password = "Aa1!" + new string('x', 125) });

        result.IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void InvalidEmail_IsRejected(string email)
    {
        var result = _validator.Validate(Valid() with { Email = email });

        result.Errors.ShouldContain(e => e.PropertyName == nameof(OnboardCustomerRequest.Email));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("+14155552671")]
    public void InvalidPhoneNumber_IsRejected(string phone)
    {
        var result = _validator.Validate(Valid() with { PhoneNumber = phone });

        result.Errors.ShouldContain(e => e.PropertyName == nameof(OnboardCustomerRequest.PhoneNumber));
    }

    [Fact]
    public void EmptyPhoneNumber_GetsOneMessage()
    {
        var result = _validator.Validate(Valid() with { PhoneNumber = "" });

        result.Errors.ShouldHaveSingleItem().ErrorMessage.ShouldBe("'Phone Number' must not be empty.");
    }

    [Fact]
    public void MissingStateAndLga_AreRejected()
    {
        var result = _validator.Validate(Valid() with { StateId = 0, LgaId = -1 });

        result.Errors.Select(e => e.PropertyName).ShouldBe(["StateId", "LgaId"], ignoreOrder: true);
    }
}

public sealed class VerifyOtpRequestValidatorTests
{
    private readonly VerifyOtpRequestValidator _validator = new(Options.Create(new OtpOptions { Length = 6 }));

    [Fact]
    public void SixDigitOtp_Passes()
    {
        _validator.Validate(new VerifyOtpRequest { PhoneNumber = "08031234567", VerificationToken = "token", Otp = "012345" })
            .IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("an-overlong-token-that-is-well-past-the-sixty-four-character-limit")]
    public void MissingOrOverlongToken_IsRejected(string token)
    {
        var result = _validator.Validate(new VerifyOtpRequest { PhoneNumber = "08031234567", VerificationToken = token, Otp = "012345" });

        result.Errors.ShouldContain(e => e.PropertyName == nameof(VerifyOtpRequest.VerificationToken));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    [InlineData("١٢٣٤٥٦")] // non-ASCII digits are not accepted
    public void MalformedOtp_IsRejected(string otp)
    {
        var result = _validator.Validate(new VerifyOtpRequest { PhoneNumber = "08031234567", Otp = otp });

        result.Errors.ShouldContain(e => e.PropertyName == nameof(VerifyOtpRequest.Otp));
    }

    [Fact]
    public void NullOtp_IsRejected_AsEmpty()
    {
        var result = _validator.Validate(new VerifyOtpRequest { PhoneNumber = "08031234567", VerificationToken = "token", Otp = null! });

        result.Errors.ShouldHaveSingleItem().ErrorMessage.ShouldBe("'Otp' must not be empty.");
    }
}

public sealed class PageRequestValidatorTests
{
    private readonly PageRequestValidator _validator = new();

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 100)]
    [InlineData(500, 20)]
    public void ValidPaging_Passes(int page, int pageSize)
    {
        _validator.Validate(new PageRequest { Page = page, PageSize = pageSize }).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(int.MaxValue, 100)] // would overflow the offset
    public void InvalidPaging_IsRejected(int page, int pageSize)
    {
        _validator.Validate(new PageRequest { Page = page, PageSize = pageSize }).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Offset_SkipsPreviousPages()
    {
        new PageRequest { Page = 3, PageSize = 20 }.Offset().ShouldBe(40);
    }

    [Fact]
    public void PagedResponse_ComputesPageCounts()
    {
        var response = new PagedResponse<int>([1, 2], Page: 2, PageSize: 2, TotalCount: 5);

        response.TotalPages.ShouldBe(3);
        response.HasNextPage.ShouldBeTrue();
        response.HasPreviousPage.ShouldBeTrue();
    }
}
