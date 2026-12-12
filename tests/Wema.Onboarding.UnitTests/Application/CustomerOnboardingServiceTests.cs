using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;
using Wema.Onboarding.UnitTests.TestSupport;

namespace Wema.Onboarding.UnitTests.Application;

public sealed class CustomerOnboardingServiceTests
{
    private const string Phone = "08031234567";
    private const string PhoneE164 = "+2348031234567";
    private const string Otp = "123456";
    private const string Token = "verification-token";

    private readonly ICustomerRepository _customers = Substitute.For<ICustomerRepository>();
    private readonly IOtpChallengeRepository _challenges = Substitute.For<IOtpChallengeRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ILocationService _locations = Substitute.For<ILocationService>();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly IOtpGenerator _otpGenerator = Substitute.For<IOtpGenerator>();
    private readonly IOtpSender _otpSender = Substitute.For<IOtpSender>();
    private readonly Sha256OtpHasher _otpHasher = new();
    private readonly FakeTimeProvider _time = new(TestData.Now);
    private readonly OtpOptions _otpOptions = new()
    {
        Length = 6,
        Lifetime = TimeSpan.FromMinutes(5),
        MaxAttempts = 3,
        ResendCooldown = TimeSpan.FromSeconds(60),
    };

    private readonly OnboardingOptions _onboardingOptions = new() { PendingRegistrationTtl = TimeSpan.FromHours(24) };

    public CustomerOnboardingServiceTests()
    {
        _locations.GetCatalogAsync(Arg.Any<CancellationToken>()).Returns(TestData.Catalog);
        _passwordHasher.Hash(Arg.Any<string>()).Returns("pbkdf2-hash");
        _otpGenerator.Generate(6).Returns(Otp);
        _otpGenerator.GenerateVerificationToken().Returns(Token);
    }

    private CustomerOnboardingService CreateSut() => new(
        _customers,
        _unitOfWork,
        _locations,
        _passwordHasher,
        new OtpIssuer(_challenges, _otpGenerator, _otpHasher, Options.Create(_otpOptions)),
        _otpSender,
        _time,
        Options.Create(_onboardingOptions),
        NullLogger<CustomerOnboardingService>.Instance);

    private static OnboardCustomerRequest ValidRequest(
        string phone = Phone,
        string email = "Ada@Example.com",
        int stateId = TestData.LagosId,
        int lgaId = TestData.IkejaId) => new()
        {
            PhoneNumber = phone,
            Email = email,
            Password = TestData.ValidPassword,
            StateId = stateId,
            LgaId = lgaId,
        };

    private Customer PendingCustomer(string email = "ada@example.com", DateTimeOffset? at = null) =>
        Customer.Register(PhoneE164, email, "old-hash", TestData.LagosId, TestData.IkejaId, at ?? TestData.Now);

    private OtpChallenge ChallengeFor(Customer customer, DateTimeOffset issuedAt, string code = Otp)
    {
        var challenge = OtpChallenge.Issue(
            customer, _otpHasher.Hash(code), _otpHasher.Hash(Token), issuedAt, _otpOptions.Lifetime, _otpOptions.MaxAttempts);
        _challenges.GetLatestForCustomerAsync(customer.Id, Arg.Any<CancellationToken>()).Returns(challenge);
        return challenge;
    }

    // ---------- Start onboarding ----------

    [Fact]
    public async Task Start_WithValidDetails_SavesPendingCustomer_AndSendsOtp()
    {
        Customer? added = null;
        _customers.Add(Arg.Do<Customer>(c => added = c));

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        added.ShouldNotBeNull();
        added.PhoneNumber.ShouldBe(PhoneE164);
        added.Email.ShouldBe("ada@example.com");
        added.PasswordHash.ShouldBe("pbkdf2-hash");
        added.Status.ShouldBe(CustomerStatus.PendingVerification);

        _challenges.Received(1).Add(Arg.Is<OtpChallenge>(c => c.Status == OtpChallengeStatus.Active));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _otpSender.Received(1).SendAsync(PhoneE164, Otp, _otpOptions.Lifetime, Arg.Any<CancellationToken>());

        result.Value.Status.ShouldBe(CustomerStatus.PendingVerification);
        result.Value.PhoneNumber.ShouldBe("+234803****567");
        result.Value.OtpExpiresAt.ShouldBe(TestData.Now + _otpOptions.Lifetime);
        result.Value.ResendAvailableAt.ShouldBe(TestData.Now + _otpOptions.ResendCooldown);
        result.Value.DevelopmentOtp.ShouldBeNull();
    }

    [Fact]
    public async Task Start_WhenOtpExposureIsEnabled_ReturnsTheOtp()
    {
        _otpOptions.ExposeOtpInResponse = true;

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.Value.DevelopmentOtp.ShouldBe(Otp);
    }

    [Fact]
    public async Task Start_WhenLgaIsNotInSelectedState_IsRejected_AndNothingIsSavedOrSent()
    {
        // Ikeja (Lagos) submitted with Abia as the state.
        var result = await CreateSut().StartOnboardingAsync(
            ValidRequest(stateId: TestData.AbiaId, lgaId: TestData.IkejaId),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe("location.lga_not_in_state");
        result.Error.Type.ShouldBe(ErrorType.Validation);
        result.Error.FieldErrors!.ShouldContainKey("lgaId");
        _customers.DidNotReceive().Add(Arg.Any<Customer>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _otpSender.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(99, TestData.IkejaId, "location.state_not_found")]
    [InlineData(TestData.LagosId, 9999, "location.lga_not_found")]
    public async Task Start_WithUnknownStateOrLga_IsRejected(int stateId, int lgaId, string expectedCode)
    {
        var result = await CreateSut().StartOnboardingAsync(ValidRequest(stateId: stateId, lgaId: lgaId), TestContext.Current.CancellationToken);

        result.Error!.Code.ShouldBe(expectedCode);
    }

    [Fact]
    public async Task Start_WithInvalidPhoneNumber_IsRejected()
    {
        var result = await CreateSut().StartOnboardingAsync(ValidRequest(phone: "12345"), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.InvalidPhoneNumber);
    }

    [Fact]
    public async Task Start_WhenPhoneAlreadyOnboarded_ReturnsConflict()
    {
        var existing = PendingCustomer();
        existing.CompleteOnboarding(TestData.Now);
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(existing);

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.PhoneAlreadyRegistered);
        _passwordHasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task Start_WhenEmailBelongsToAnOnboardedCustomer_ReturnsConflict()
    {
        var other = Customer.Register("+2348099999999", "ada@example.com", "h", TestData.LagosId, TestData.IkejaId, TestData.Now);
        other.CompleteOnboarding(TestData.Now);
        _customers.GetByEmailAsync("ada@example.com", Arg.Any<CancellationToken>()).Returns(other);

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.EmailAlreadyRegistered);
    }

    [Fact]
    public async Task Start_WhenEmailIsHeldByARecentPendingRegistration_ReturnsConflict()
    {
        var other = Customer.Register("+2348099999999", "ada@example.com", "h", TestData.LagosId, TestData.IkejaId, TestData.Now);
        _customers.GetByEmailAsync("ada@example.com", Arg.Any<CancellationToken>()).Returns(other);
        _time.Advance(TimeSpan.FromHours(1));

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.EmailPendingVerification);
        _customers.DidNotReceive().Remove(Arg.Any<Customer>());
    }

    [Fact]
    public async Task Start_WhenEmailIsHeldByAnAbandonedPendingRegistration_RemovesItAndProceeds()
    {
        var abandoned = Customer.Register("+2348099999999", "ada@example.com", "h", TestData.LagosId, TestData.IkejaId, TestData.Now);
        _customers.GetByEmailAsync("ada@example.com", Arg.Any<CancellationToken>()).Returns(abandoned);
        _time.Advance(TimeSpan.FromHours(25));

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        _customers.Received(1).Remove(abandoned);
        _customers.Received(1).Add(Arg.Is<Customer>(c => c.PhoneNumber == PhoneE164));
    }

    [Fact]
    public async Task Start_AgainForSamePendingPhone_AfterCooldown_UpdatesDetails_AndSupersedesOldOtp()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        var oldChallenge = ChallengeFor(pending, TestData.Now);
        _time.Advance(TimeSpan.FromMinutes(2));

        var result = await CreateSut().StartOnboardingAsync(
            ValidRequest(email: "ada.new@example.com", stateId: TestData.AbiaId, lgaId: TestData.AbaNorthId),
            TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        _customers.DidNotReceive().Add(Arg.Any<Customer>());
        pending.Email.ShouldBe("ada.new@example.com");
        pending.StateId.ShouldBe(TestData.AbiaId);
        pending.LgaId.ShouldBe(TestData.AbaNorthId);
        oldChallenge.Status.ShouldBe(OtpChallengeStatus.Superseded);
        _challenges.Received(1).Add(Arg.Is<OtpChallenge>(c => c != oldChallenge));
    }

    [Fact]
    public async Task Start_AgainForSamePendingPhone_WithinCooldown_ReturnsTooManyRequests()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        ChallengeFor(pending, TestData.Now);
        _time.Advance(TimeSpan.FromSeconds(20));

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.Error!.Code.ShouldBe("otp.resend_too_soon");
        result.Error.Type.ShouldBe(ErrorType.TooManyRequests);
        result.Error.RetryAfter.ShouldBe(TimeSpan.FromSeconds(40));
        await _otpSender.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default, TestContext.Current.CancellationToken);
        _passwordHasher.DidNotReceiveWithAnyArgs().Hash(default!);
        await _customers.DidNotReceiveWithAnyArgs().GetByEmailAsync(default!, TestContext.Current.CancellationToken);
        _customers.DidNotReceiveWithAnyArgs().Remove(default!);
    }

    [Fact]
    public async Task Start_WhenAConcurrentRegistrationWinsTheRace_ReturnsConflict_AndSendsNoOtp()
    {
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DuplicateRecordException("duplicate")));

        var result = await CreateSut().StartOnboardingAsync(ValidRequest(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.RegistrationConflict);
        await _otpSender.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default, TestContext.Current.CancellationToken);
    }

    // ---------- Verify OTP ----------

    private static VerifyOtpRequest Verify(string otp = Otp, string token = Token) =>
        new() { PhoneNumber = Phone, VerificationToken = token, Otp = otp };

    [Fact]
    public async Task Verify_WithATokenThatIsNotTheLatest_IsRejected_WithoutUsingAnAttempt()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        var challenge = ChallengeFor(pending, TestData.Now);

        var result = await CreateSut().VerifyOtpAsync(Verify(token: "some-other-token"), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(OtpErrors.VerificationTokenMismatch);
        challenge.FailedAttempts.ShouldBe(0);
        pending.Status.ShouldBe(CustomerStatus.PendingVerification);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Verify_AfterSomeoneElseResubmitsThePhoneNumber_TheOwnersOtpCannotConfirmTheirDetails()
    {
        Customer? saved = null;
        OtpChallenge? latest = null;
        _customers.When(c => c.Add(Arg.Any<Customer>())).Do(call => saved = call.Arg<Customer>());
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(_ => saved);
        _challenges.When(c => c.Add(Arg.Any<OtpChallenge>())).Do(call => latest = call.Arg<OtpChallenge>());
        _challenges.GetLatestForCustomerAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => latest);
        _otpGenerator.Generate(6).Returns("111111", "222222");
        _otpGenerator.GenerateVerificationToken().Returns("owner-token", "other-token");
        var sut = CreateSut();
        var ct = TestContext.Current.CancellationToken;

        var owner = await sut.StartOnboardingAsync(ValidRequest(email: "owner@example.com"), ct);
        _time.Advance(TimeSpan.FromSeconds(61));
        var other = await sut.StartOnboardingAsync(ValidRequest(email: "other@example.com"), ct);

        // The second code goes to the owner's phone; they enter it together with their own token.
        var result = await sut.VerifyOtpAsync(
            new VerifyOtpRequest { PhoneNumber = Phone, VerificationToken = owner.Value.VerificationToken, Otp = "222222" }, ct);

        owner.Value.VerificationToken.ShouldBe("owner-token");
        other.Value.VerificationToken.ShouldBe("other-token");
        result.Error.ShouldBe(OtpErrors.VerificationTokenMismatch);
        saved!.Status.ShouldBe(CustomerStatus.PendingVerification);
        latest!.Status.ShouldBe(OtpChallengeStatus.Active);
    }

    [Fact]
    public async Task Verify_WithCorrectOtp_CompletesOnboarding()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        var challenge = ChallengeFor(pending, TestData.Now);
        _time.Advance(TimeSpan.FromMinutes(1));

        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        pending.Status.ShouldBe(CustomerStatus.Onboarded);
        pending.OnboardedAt.ShouldBe(TestData.Now.AddMinutes(1));
        challenge.Status.ShouldBe(OtpChallengeStatus.Verified);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());

        result.Value.Status.ShouldBe(CustomerStatus.Onboarded);
        result.Value.State.ShouldBe(new LocationReference(TestData.LagosId, "Lagos"));
        result.Value.Lga.ShouldBe(new LocationReference(TestData.IkejaId, "Ikeja"));
    }

    [Fact]
    public async Task Verify_WithWrongOtp_ReportsRemainingAttempts_AndPersistsTheFailedAttempt()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        var challenge = ChallengeFor(pending, TestData.Now);

        var result = await CreateSut().VerifyOtpAsync(Verify("999999"), TestContext.Current.CancellationToken);

        result.Error!.Code.ShouldBe("otp.invalid");
        result.Error.Message.ShouldContain("2 attempt(s) remaining");
        challenge.FailedAttempts.ShouldBe(1);
        pending.Status.ShouldBe(CustomerStatus.PendingVerification);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Verify_AfterTooManyWrongAttempts_LocksTheOtp()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        ChallengeFor(pending, TestData.Now);
        var sut = CreateSut();

        await sut.VerifyOtpAsync(Verify("111111"), TestContext.Current.CancellationToken);
        await sut.VerifyOtpAsync(Verify("222222"), TestContext.Current.CancellationToken);
        var third = await sut.VerifyOtpAsync(Verify("333333"), TestContext.Current.CancellationToken);
        var correctButLocked = await sut.VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        third.Error.ShouldBe(OtpErrors.Locked);
        correctButLocked.Error.ShouldBe(OtpErrors.Locked);
        pending.Status.ShouldBe(CustomerStatus.PendingVerification);
    }

    [Fact]
    public async Task Verify_AfterExpiry_IsRejected()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        ChallengeFor(pending, TestData.Now);
        _time.Advance(_otpOptions.Lifetime);

        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(OtpErrors.Expired);
        pending.Status.ShouldBe(CustomerStatus.PendingVerification);
    }

    [Fact]
    public async Task Verify_WithASupersededOtp_IsRejected()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        ChallengeFor(pending, TestData.Now).Supersede();

        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(OtpErrors.NotActive);
    }

    [Fact]
    public async Task Verify_ForUnknownPhone_ReturnsNotFound()
    {
        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.OnboardingNotFound);
    }

    [Fact]
    public async Task Verify_WhenAlreadyOnboarded_ReturnsConflict()
    {
        var customer = PendingCustomer();
        customer.CompleteOnboarding(TestData.Now);
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(customer);

        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.OnboardingAlreadyCompleted);
    }

    [Fact]
    public async Task Verify_WithNoOtpIssued_ReturnsNotActive()
    {
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(PendingCustomer());

        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(OtpErrors.NotActive);
    }

    [Fact]
    public async Task Verify_WhenAConcurrentRequestChangedTheOtp_ReturnsConflict()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        ChallengeFor(pending, TestData.Now);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ConcurrencyConflictException("race")));

        var result = await CreateSut().VerifyOtpAsync(Verify(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.ConcurrentUpdate);
    }

    // ---------- Resend OTP ----------

    private static ResendOtpRequest Resend(string token = Token) => new() { PhoneNumber = Phone, VerificationToken = token };

    [Fact]
    public async Task Resend_WithATokenThatIsNotTheLatest_IsRejected()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        var old = ChallengeFor(pending, TestData.Now);
        _time.Advance(TimeSpan.FromSeconds(61));

        var result = await CreateSut().ResendOtpAsync(Resend("some-other-token"), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(OtpErrors.VerificationTokenMismatch);
        old.Status.ShouldBe(OtpChallengeStatus.Active);
        _challenges.DidNotReceive().Add(Arg.Any<OtpChallenge>());
    }

    [Fact]
    public async Task Resend_AfterCooldown_IssuesNewOtp_AndSupersedesTheOldOne()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        var old = ChallengeFor(pending, TestData.Now);
        _time.Advance(TimeSpan.FromSeconds(61));

        var result = await CreateSut().ResendOtpAsync(Resend(), TestContext.Current.CancellationToken);

        result.IsSuccess.ShouldBeTrue();
        old.Status.ShouldBe(OtpChallengeStatus.Superseded);
        _challenges.Received(1).Add(Arg.Any<OtpChallenge>());
        await _otpSender.Received(1).SendAsync(PhoneE164, Otp, _otpOptions.Lifetime, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resend_WithinCooldown_ReturnsTooManyRequests()
    {
        var pending = PendingCustomer();
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(pending);
        ChallengeFor(pending, TestData.Now);
        _time.Advance(TimeSpan.FromSeconds(30));

        var result = await CreateSut().ResendOtpAsync(Resend(), TestContext.Current.CancellationToken);

        result.Error!.Type.ShouldBe(ErrorType.TooManyRequests);
        result.Error.RetryAfter.ShouldBe(TimeSpan.FromSeconds(30));
        _challenges.DidNotReceive().Add(Arg.Any<OtpChallenge>());
    }

    [Fact]
    public async Task Resend_WhenAlreadyOnboarded_ReturnsConflict()
    {
        var customer = PendingCustomer();
        customer.CompleteOnboarding(TestData.Now);
        _customers.GetByPhoneNumberAsync(PhoneE164, Arg.Any<CancellationToken>()).Returns(customer);

        var result = await CreateSut().ResendOtpAsync(Resend(), TestContext.Current.CancellationToken);

        result.Error.ShouldBe(CustomerErrors.OnboardingAlreadyCompleted);
    }
}
