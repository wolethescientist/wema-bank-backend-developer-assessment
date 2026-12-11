namespace Wema.Onboarding.Application.Common;

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasNextPage => Page < TotalPages;

    public bool HasPreviousPage => Page > 1;
}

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

    public int Offset() => (Page - 1) * PageSize;
}
