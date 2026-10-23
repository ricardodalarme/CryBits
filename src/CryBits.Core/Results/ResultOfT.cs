namespace CryBits.Core.Results;

/// <summary>
/// The outcome of an operation that either produces a value or fails with an <see cref="Results.Error"/>.
/// </summary>
/// <remarks>
/// <para>
/// Expected failures travel through the return value so callers cannot forget them and no exception is
/// used for control flow.
/// </para>
/// <para>
/// The default value is a failure, so an uninitialized result never reads as success and <see cref="Value"/>
/// never silently returns <c>default</c>. Always construct results with <see cref="Ok"/> or
/// <see cref="Fail"/>; a default value carries an empty error and should only be observed as
/// <see cref="IsFailure"/>.
/// </para>
/// <para>
/// <see cref="Value"/> is only readable on success and <see cref="Error"/> only on failure; reading the
/// wrong member is a programming error and throws <see cref="InvalidOperationException"/>.
/// </para>
/// </remarks>
/// <typeparam name="T">The success value type.</typeparam>
public readonly struct Result<T> : IEquatable<Result<T>>
{
    private readonly T _value;
    private readonly Error _error;
    private readonly bool _isSuccess;

    private Result(T value, Error error, bool isSuccess)
    {
        _value = value;
        _error = error;
        _isSuccess = isSuccess;
    }

    /// <summary>Returns <see langword="true"/> when the operation succeeded.</summary>
    public bool IsSuccess => _isSuccess;

    /// <summary>Returns <see langword="true"/> when the operation failed.</summary>
    public bool IsFailure => !_isSuccess;

    /// <summary>The success value.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure and carries no value.</exception>
    public T Value =>
        _isSuccess
            ? _value
            : throw new InvalidOperationException($"A failed result carries no value. Error: {_error.Code}.");

    /// <summary>The failure reason.</summary>
    /// <exception cref="InvalidOperationException">The result is a success and carries no error.</exception>
    public Error Error =>
        _isSuccess
            ? throw new InvalidOperationException("A successful result carries no error.")
            : _error;

    /// <summary>Creates a successful result.</summary>
    /// <param name="value">The success value, which may be <see langword="null"/> when <typeparamref name="T"/> allows it.</param>
    /// <returns>A result that carries <paramref name="value"/>.</returns>
    public static Result<T> Ok(T value) => new(value, default, true);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The failure reason.</param>
    /// <returns>A result that carries <paramref name="error"/>.</returns>
    public static Result<T> Fail(Error error) => new(default!, error, false);

    /// <inheritdoc />
    public bool Equals(Result<T> other) =>
        _isSuccess == other._isSuccess
        && EqualityComparer<Error>.Default.Equals(_error, other._error)
        && EqualityComparer<T>.Default.Equals(_value, other._value);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Result<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_isSuccess, _error, _value);

    /// <summary>Compares two results for equality.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the outcome and the value or error match.</returns>
    public static bool operator ==(Result<T> left, Result<T> right) => left.Equals(right);

    /// <summary>Compares two results for inequality.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the outcomes differ.</returns>
    public static bool operator !=(Result<T> left, Result<T> right) => !left.Equals(right);
}
