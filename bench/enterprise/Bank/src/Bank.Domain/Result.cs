namespace Bank.Domain;

/// <summary>A validation or business error, by code.</summary>
public sealed record Error(string Code, string Message)
{
    public static Error NotFound(string what) => new($"{what}.notFound", $"{what} was not found.");
}

/// <summary>The outcome of an operation that can fail on business rules.</summary>
public sealed class Result<T>
{
    private Result(T? value, IReadOnlyList<Error> errors)
    {
        Value = value;
        Errors = errors;
    }

    public T? Value { get; }

    public IReadOnlyList<Error> Errors { get; }

    public bool IsSuccess => Errors.Count == 0;

    public static Result<T> Ok(T value) => new(value, []);

    public static Result<T> Fail(params Error[] errors) => new(default, errors);

    public static Result<T> Fail(IReadOnlyList<Error> errors) => new(default, errors);

    public Result<TOut> Map<TOut>(Func<T, TOut> map) => IsSuccess ? Result<TOut>.Ok(map(Value!)) : Result<TOut>.Fail(Errors);

    public bool HasError(string code) => Errors.Any(e => e.Code == code);
}
