namespace Shared.Results;

public sealed class Result<T>
{
    private readonly T? _value;
    private readonly Error? _error;

    private Result(T value) { IsSuccess = true; _value = value; }
    private Result(Error error) { _error = error ?? throw new ArgumentNullException(nameof(error)); }

    public bool IsSuccess { get; }
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");
    public Error Error => !IsSuccess ? _error! : throw new InvalidOperationException("A successful result has no error.");
    public static Result<T> Success(T value) => new(value);
    public static Result<T> Failure(Error error) => new(error);
}
