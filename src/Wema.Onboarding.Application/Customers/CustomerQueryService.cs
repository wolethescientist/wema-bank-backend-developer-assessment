using Wema.Onboarding.Application.Abstractions;
using Wema.Onboarding.Application.Common;

namespace Wema.Onboarding.Application.Customers;

public interface ICustomerQueryService
{
    /// <summary>Customers who have completed onboarding, newest first.</summary>
    Task<PagedResponse<CustomerResponse>> GetOnboardedCustomersAsync(PageRequest page, CancellationToken cancellationToken);

    Task<Result<CustomerResponse>> GetOnboardedCustomerAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Read side: no tracking, straight projection to response DTOs.</summary>
public sealed class CustomerQueryService(ICustomerRepository customers) : ICustomerQueryService
{
    public Task<PagedResponse<CustomerResponse>> GetOnboardedCustomersAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        return customers.GetOnboardedPageAsync(page, cancellationToken);
    }

    public async Task<Result<CustomerResponse>> GetOnboardedCustomerAsync(Guid id, CancellationToken cancellationToken)
    {
        var customer = await customers.GetOnboardedByIdAsync(id, cancellationToken);
        return customer is null ? CustomerErrors.CustomerNotFound(id) : customer;
    }
}
