using System.Diagnostics.CodeAnalysis;

namespace Wema.Onboarding.Application.Common;

/// <summary>Category of a failure; the API layer maps each one to an HTTP status code.</summary>
public enum ErrorType
{
    Validation = 1,
    NotFound = 2,
    Conflict = 3,
    TooManyRequests = 4,
    ServiceUnavailable = 5,
}

/// <summary>An expected business failure. Exceptions are reserved for genuinely unexpected faults.</summary>
public sealed record Error(string Code, string Message, ErrorType Type)
{
    /// <summary>Per-field messages for validation failures.</summary>
    public IReadOnlyDictionary<string, string[]>? FieldErrors { get; init; }

    /// <summary>For <see cref="ErrorType.TooManyRequests"/>: how long the client should wait.</summary>
    public TimeSpan? RetryAfter { get; init; }

    public static Error Validation(string code, string message, string field) =>
        new(code, message, ErrorType.Validation)
        {
            FieldErrors = new Dictionary<string, string[]>(1) { [field] = [message] },
        };
}

/// <summary>Outcome of an operation that returns no value.</summary>
public class Result
{
    protected Result(Error? error) => Error = error;

    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    public static Result Success() => new(null);

    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>Outcome of an operation that returns a <typeparamref name="T"/> on success.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value)
        : base(null) => _value = value;

    private Result(Error error)
        : base(error)
    {
    }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(error);
    }

    public static implicit operator Result<T>(T value) => Success(value);

    public static implicit operator Result<T>(Error error) => Failure(error);
}
