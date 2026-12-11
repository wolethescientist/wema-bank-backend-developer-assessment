using FluentValidation;

namespace Wema.Onboarding.Application.Common;

public sealed class PageRequestValidator : AbstractValidator<PageRequest>
{
    public PageRequestValidator()
    {
        // Upper bound keeps (Page - 1) * PageSize from overflowing.
        RuleFor(x => x.Page).InclusiveBetween(1, int.MaxValue / PageRequest.MaxPageSize);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PageRequest.MaxPageSize);
    }
}
