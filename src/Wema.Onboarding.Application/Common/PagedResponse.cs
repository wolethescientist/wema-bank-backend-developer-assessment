namespace Wema.Onboarding.Application.Common;

/// <summary>One page of a larger result set.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasNextPage => Page < TotalPages;

    public bool HasPreviousPage => Page > 1;
}

/// <summary>Paging parameters with safe bounds, so no request can load an unbounded result set.</summary>
public sealed record PageRequest
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary>1-based page number.</summary>
    /// <example>1</example>
    public int Page { get; init; } = 1;

    /// <summary>Items per page (1–100).</summary>
    /// <example>20</example>
    public int PageSize { get; init; } = DefaultPageSize;

    /// <summary>Rows to skip for this page.</summary>
    public int Offset() => (Page - 1) * PageSize;
}
