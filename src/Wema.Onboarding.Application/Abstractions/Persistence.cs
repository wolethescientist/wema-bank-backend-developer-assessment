using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Application.Abstractions;

public interface ICustomerRepository
{
    /// <summary>Loads a customer for update, by E.164 phone number.</summary>
    Task<Customer?> GetByPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken);

    /// <summary>Loads a customer for update, by normalised email.</summary>
    Task<Customer?> GetByEmailAsync(string email, CancellationToken cancellationToken);

    void Add(Customer customer);

    void Remove(Customer customer);

    /// <summary>Read-only page of onboarded customers, projected straight to the response shape.</summary>
    Task<PagedResponse<CustomerResponse>> GetOnboardedPageAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Read-only lookup of one onboarded customer.</summary>
    Task<CustomerResponse?> GetOnboardedByIdAsync(Guid id, CancellationToken cancellationToken);
}

public interface IOtpChallengeRepository
{
    /// <summary>The most recently issued challenge for a customer, loaded for update.</summary>
    Task<OtpChallenge?> GetLatestForCustomerAsync(Guid customerId, CancellationToken cancellationToken);

    void Add(OtpChallenge challenge);
}

public interface ILocationRepository
{
    /// <summary>All states with their LGAs, read-only.</summary>
    Task<IReadOnlyList<StateWithLgas>> GetStatesWithLgasAsync(CancellationToken cancellationToken);
}

/// <summary>Commits all tracked changes in one transaction.</summary>
public interface IUnitOfWork
{
    /// <exception cref="DuplicateRecordException">A unique constraint was violated (e.g. a concurrent registration).</exception>
    /// <exception cref="ConcurrencyConflictException">The record was changed by another request.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>A save broke a unique constraint, usually because two requests raced each other.</summary>
public sealed class DuplicateRecordException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>A save lost an optimistic-concurrency race.</summary>
public sealed class ConcurrencyConflictException(string message, Exception? innerException = null)
    : Exception(message, innerException);
