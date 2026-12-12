using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Application.Customers;

public interface ICustomerOnboardingService
{
    Task<Result<OtpDispatchResponse>> StartOnboardingAsync(OnboardCustomerRequest request, CancellationToken cancellationToken);

    Task<Result<CustomerResponse>> VerifyOtpAsync(VerifyOtpRequest request, CancellationToken cancellationToken);

    Task<Result<OtpDispatchResponse>> ResendOtpAsync(ResendOtpRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Two-step onboarding: details are saved as <see cref="CustomerStatus.PendingVerification"/>, and the
/// customer only becomes <see cref="CustomerStatus.Onboarded"/> after the OTP sent to their phone is verified.
/// </summary>
public sealed partial class CustomerOnboardingService(
    ICustomerRepository customers,
    IUnitOfWork unitOfWork,
    ILocationService locations,
    IPasswordHasher passwordHasher,
    OtpIssuer otpIssuer,
    IOtpSender otpSender,
    TimeProvider timeProvider,
    IOptions<OnboardingOptions> onboardingOptions,
    ILogger<CustomerOnboardingService> logger) : ICustomerOnboardingService
{
    private readonly TimeSpan _pendingRegistrationTtl = onboardingOptions.Value.PendingRegistrationTtl;

    public async Task<Result<OtpDispatchResponse>> StartOnboardingAsync(
        OnboardCustomerRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!NigerianPhoneNumber.TryNormalize(request.PhoneNumber, out var phoneNumber))
        {
            return CustomerErrors.InvalidPhoneNumber;
        }

        var email = NormalizeEmail(request.Email);

        // Business rule: the LGA must belong to the selected state. Checked against the cached catalog.
        var catalog = await locations.GetCatalogAsync(cancellationToken);
        var residence = catalog.ResolveResidence(request.StateId, request.LgaId);
        if (!residence.IsSuccess)
        {
            return residence.Error;
        }

        var now = timeProvider.GetUtcNow();

        var customer = await customers.GetByPhoneNumberAsync(phoneNumber, cancellationToken);
        if (customer is { IsOnboarded: true })
        {
            return CustomerErrors.PhoneAlreadyRegistered;
        }

        // Same phone number, never verified: let the customer start again, but respect the OTP cooldown.
        OtpChallenge? previousOtp = null;
        if (customer is not null)
        {
            previousOtp = await otpIssuer.GetLatestAsync(customer, cancellationToken);
            var cooldown = otpIssuer.EnsureCooldownElapsed(previousOtp, now);
            if (!cooldown.IsSuccess)
            {
                return cooldown.Error;
            }
        }

        var emailCheck = await EnsureEmailAvailableAsync(email, customer, now, cancellationToken);
        if (!emailCheck.IsSuccess)
        {
            return emailCheck.Error;
        }

        // Hashing is deliberately slow, so it runs only after the cheap checks have passed.
        var passwordHash = passwordHasher.Hash(request.Password);

        if (customer is null)
        {
            customer = Customer.Register(phoneNumber, email, passwordHash, request.StateId, request.LgaId, now);
            customers.Add(customer);
        }
        else
        {
            customer.UpdatePendingRegistration(email, passwordHash, request.StateId, request.LgaId, now);
        }

        var issued = otpIssuer.Issue(customer, previousOtp, now);
        return await SaveAndSendOtpAsync(customer, issued, cancellationToken);
    }

    public async Task<Result<OtpDispatchResponse>> ResendOtpAsync(
        ResendOtpRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var lookup = await FindPendingCustomerAsync(request.PhoneNumber, cancellationToken);
        if (!lookup.IsSuccess)
        {
            return lookup.Error;
        }

        var customer = lookup.Value;
        var now = timeProvider.GetUtcNow();

        var latest = await otpIssuer.GetLatestAsync(customer, cancellationToken);
        if (latest is null || !otpIssuer.IsIssuedFor(latest, request.VerificationToken))
        {
            return OtpErrors.VerificationTokenMismatch;
        }

        var cooldown = otpIssuer.EnsureCooldownElapsed(latest, now);
        if (!cooldown.IsSuccess)
        {
            return cooldown.Error;
        }

        var issued = otpIssuer.Issue(customer, latest, now);
        return await SaveAndSendOtpAsync(customer, issued, cancellationToken);
    }

    public async Task<Result<CustomerResponse>> VerifyOtpAsync(
        VerifyOtpRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var lookup = await FindPendingCustomerAsync(request.PhoneNumber, cancellationToken);
        if (!lookup.IsSuccess)
        {
            return lookup.Error;
        }

        var customer = lookup.Value;
        var challenge = await otpIssuer.GetLatestAsync(customer, cancellationToken);
        if (challenge is null)
        {
            return OtpErrors.NotActive;
        }

        // A re-submission of step 1 replaces the pending details and issues a new token. Requiring the
        // token stops someone else's re-submission from being confirmed by the phone owner's OTP.
        if (!otpIssuer.IsIssuedFor(challenge, request.VerificationToken))
        {
            return OtpErrors.VerificationTokenMismatch;
        }

        var now = timeProvider.GetUtcNow();
        var outcome = otpIssuer.Verify(challenge, request.Otp, now);
        if (outcome == OtpVerificationResult.Verified)
        {
            customer.CompleteOnboarding(now);
        }

        // Saved for every outcome: failed attempts, expiry and lock-out must be persisted too.
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            return CustomerErrors.ConcurrentUpdate;
        }

        switch (outcome)
        {
            case OtpVerificationResult.Verified:
                LogOnboardingCompleted(logger, customer.Id, NigerianPhoneNumber.Mask(customer.PhoneNumber));
                var catalog = await locations.GetCatalogAsync(cancellationToken);
                return ToResponse(customer, catalog);
            case OtpVerificationResult.InvalidCode:
                LogOtpRejected(logger, customer.Id, outcome);
                return OtpErrors.Invalid(challenge.RemainingAttempts);
            case OtpVerificationResult.Locked:
                LogOtpRejected(logger, customer.Id, outcome);
                return OtpErrors.Locked;
            case OtpVerificationResult.Expired:
                return OtpErrors.Expired;
            default:
                return OtpErrors.NotActive;
        }
    }

    internal static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    internal static CustomerResponse ToResponse(Customer customer, LocationCatalog catalog)
    {
        var residence = catalog.ResolveResidence(customer.StateId, customer.LgaId);
        var (state, lga) = residence.IsSuccess
            ? (residence.Value.State, residence.Value.Lga)
            : (new LocationReference(customer.StateId, string.Empty), new LocationReference(customer.LgaId, string.Empty));

        return new CustomerResponse(
            customer.Id,
            customer.PhoneNumber,
            customer.Email,
            state,
            lga,
            customer.Status,
            customer.CreatedAt,
            customer.OnboardedAt);
    }

    private async Task<Result<Customer>> FindPendingCustomerAsync(string rawPhoneNumber, CancellationToken cancellationToken)
    {
        if (!NigerianPhoneNumber.TryNormalize(rawPhoneNumber, out var phoneNumber))
        {
            return CustomerErrors.InvalidPhoneNumber;
        }

        var customer = await customers.GetByPhoneNumberAsync(phoneNumber, cancellationToken);
        if (customer is null)
        {
            return CustomerErrors.OnboardingNotFound;
        }

        return customer.IsOnboarded ? CustomerErrors.OnboardingAlreadyCompleted : customer;
    }

    /// <summary>
    /// The email may not belong to another customer. A pending registration that has sat unverified
    /// for longer than the TTL is treated as abandoned and removed, so it cannot block the address forever.
    /// </summary>
    private async Task<Result> EnsureEmailAvailableAsync(
        string email,
        Customer? samePhoneCustomer,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (samePhoneCustomer is not null && string.Equals(samePhoneCustomer.Email, email, StringComparison.Ordinal))
        {
            return Result.Success();
        }

        var emailOwner = await customers.GetByEmailAsync(email, cancellationToken);
        if (emailOwner is null || ReferenceEquals(emailOwner, samePhoneCustomer))
        {
            return Result.Success();
        }

        if (emailOwner.IsOnboarded)
        {
            return CustomerErrors.EmailAlreadyRegistered;
        }

        if (now - emailOwner.UpdatedAt < _pendingRegistrationTtl)
        {
            return CustomerErrors.EmailPendingVerification;
        }

        LogAbandonedRegistrationRemoved(logger, emailOwner.Id);
        customers.Remove(emailOwner);
        return Result.Success();
    }

    private async Task<Result<OtpDispatchResponse>> SaveAndSendOtpAsync(
        Customer customer,
        IssuedOtp issued,
        CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateRecordException)
        {
            return CustomerErrors.RegistrationConflict;
        }
        catch (ConcurrencyConflictException)
        {
            return CustomerErrors.ConcurrentUpdate;
        }

        // The OTP is committed, so send it even if the caller disconnects now; otherwise the
        // customer would hold a valid challenge they never received until the cooldown passes.
        await otpSender.SendAsync(customer.PhoneNumber, issued.Code, otpIssuer.Lifetime, CancellationToken.None);

        var maskedPhone = NigerianPhoneNumber.Mask(customer.PhoneNumber);
        LogOtpIssued(logger, customer.Id, maskedPhone);

        return new OtpDispatchResponse(
            customer.Id,
            issued.VerificationToken,
            maskedPhone,
            customer.Status,
            issued.Challenge.ExpiresAt,
            otpIssuer.ResendAvailableAt(issued.Challenge))
        {
            DevelopmentOtp = otpIssuer.ExposeOtpInResponse ? issued.Code : null,
        };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "OTP issued for customer {CustomerId} ({MaskedPhone})")]
    private static partial void LogOtpIssued(ILogger logger, Guid customerId, string maskedPhone);

    [LoggerMessage(Level = LogLevel.Information, Message = "Onboarding completed for customer {CustomerId} ({MaskedPhone})")]
    private static partial void LogOnboardingCompleted(ILogger logger, Guid customerId, string maskedPhone);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OTP rejected for customer {CustomerId}: {Outcome}")]
    private static partial void LogOtpRejected(ILogger logger, Guid customerId, OtpVerificationResult outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed abandoned pending registration {CustomerId} to free its email address")]
    private static partial void LogAbandonedRegistrationRemoved(ILogger logger, Guid customerId);
}
