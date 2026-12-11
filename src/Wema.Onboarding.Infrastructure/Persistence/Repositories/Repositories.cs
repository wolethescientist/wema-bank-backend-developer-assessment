using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;
using Wema.Onboarding.Application.Customers;
using Wema.Onboarding.Application.Locations;
using Wema.Onboarding.Domain.Customers;
using Wema.Onboarding.Domain.Otp;

namespace Wema.Onboarding.Infrastructure.Persistence.Repositories;

internal sealed class CustomerRepository(OnboardingDbContext db) : ICustomerRepository
{
    // Projection runs in SQL: only the needed columns are read and nothing is change-tracked.
    private static readonly Expression<Func<Customer, CustomerResponse>> ToResponse = c => new CustomerResponse(
        c.Id,
        c.PhoneNumber,
        c.Email,
        new LocationReference(c.StateId, c.State!.Name),
        new LocationReference(c.LgaId, c.Lga!.Name),
        c.Status,
        c.CreatedAt,
        c.OnboardedAt);

    public Task<Customer?> GetByPhoneNumberAsync(string phoneNumber, CancellationToken cancellationToken) =>
        db.Customers.FirstOrDefaultAsync(c => c.PhoneNumber == phoneNumber, cancellationToken);

    public Task<Customer?> GetByEmailAsync(string email, CancellationToken cancellationToken) =>
        db.Customers.FirstOrDefaultAsync(c => c.Email == email, cancellationToken);

    public void Add(Customer customer) => db.Customers.Add(customer);

    public void Remove(Customer customer) => db.Customers.Remove(customer);

    public async Task<PagedResponse<CustomerResponse>> GetOnboardedPageAsync(PageRequest page, CancellationToken cancellationToken)
    {
        var onboarded = db.Customers.AsNoTracking().Where(c => c.Status == CustomerStatus.Onboarded);

        var totalCount = await onboarded.CountAsync(cancellationToken);
        if (totalCount == 0 || page.Offset() >= totalCount)
        {
            return new PagedResponse<CustomerResponse>([], page.Page, page.PageSize, totalCount);
        }

        var items = await onboarded
            .OrderByDescending(c => c.OnboardedAt)
            .ThenBy(c => c.Id)
            .Skip(page.Offset())
            .Take(page.PageSize)
            .Select(ToResponse)
            .ToListAsync(cancellationToken);

        return new PagedResponse<CustomerResponse>(items, page.Page, page.PageSize, totalCount);
    }

    public Task<CustomerResponse?> GetOnboardedByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Customers
            .AsNoTracking()
            .Where(c => c.Id == id && c.Status == CustomerStatus.Onboarded)
            .Select(ToResponse)
            .FirstOrDefaultAsync(cancellationToken);
}

internal sealed class OtpChallengeRepository(OnboardingDbContext db) : IOtpChallengeRepository
{
    public Task<OtpChallenge?> GetLatestForCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
        db.OtpChallenges
            .Where(o => o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(OtpChallenge challenge) => db.OtpChallenges.Add(challenge);
}

internal sealed class LocationRepository(OnboardingDbContext db) : ILocationRepository
{
    public async Task<IReadOnlyList<StateWithLgas>> GetStatesWithLgasAsync(CancellationToken cancellationToken) =>
        await db.States
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .Select(s => new StateWithLgas(
                s.Id,
                s.Name,
                s.Code,
                s.Lgas.OrderBy(l => l.Name).Select(l => new LgaResponse(l.Id, l.Name)).ToList()))
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
}
