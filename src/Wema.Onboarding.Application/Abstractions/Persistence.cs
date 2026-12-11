using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Application.Abstractions;

public interface ICustomerRepository
{
    Task<Customer?> GetByPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken);

    Task<Customer?> GetByEmailAsync(string email, CancellationToken cancellationToken);

    void Add(Customer customer);

    void Remove(Customer customer);

    Task<PagedResponse<CustomerResponse>> GetOnboardedPageAsync(PageRequest page, CancellationToken cancellationToken);

    Task<CustomerResponse?> GetOnboardedByIdAsync(Guid id, CancellationToken cancellationToken);
}

public interface IOtpChallengeRepository
{
    Task<OtpChallenge?> GetLatestForCustomerAsync(Guid customerId, CancellationToken cancellationToken);

    void Add(OtpChallenge challenge);
}

public interface ILocationRepository
{
    Task<IReadOnlyList<StateWithLgas>> GetStatesWithLgasAsync(CancellationToken cancellationToken);
}

public interface IUnitOfWork
{
    /// <exception cref="DuplicateRecordException">A unique constraint was violated (e.g. a concurrent registration).</exception>
    /// <exception cref="ConcurrencyConflictException">The record was changed by another request.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed class DuplicateRecordException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class ConcurrencyConflictException(string message, Exception? innerException = null)
    : Exception(message, innerException);
