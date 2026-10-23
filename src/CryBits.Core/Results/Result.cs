namespace CryBits.Core.Results;

/// <summary>
/// The outcome of an operation that either succeeds or fails with an <see cref="Results.Error"/>.
/// </summary>
/// <remarks>
/// <para>
/// Expected failures travel through the return value so callers cannot forget them and no exception is
/// used for control flow.
/// </para>
/// <para>
/// The default value is a failure, so an uninitialized result never reads as success. Always construct
/// results with <see cref="Ok"/> or <see cref="Fail"/>; a default value carries an empty error and
/// should only be observed as <see cref="IsFailure"/>.
/// </para>
/// </remarks>
public readonly struct Result : IEquatable<Result>
{
    private readonly bool _isSuccess;
    private readonly Error _error;

    private Result(bool isSuccess, Error error)
    {
        _isSuccess = isSuccess;
        _error = error;
    }

    /// <summary>Returns <see langword="true"/> when the operation succeeded.</summary>
    public bool IsSuccess => _isSuccess;

    /// <summary>Returns <see langword="true"/> when the operation failed.</summary>
    public bool IsFailure => !_isSuccess;

    /// <summary>The failure reason.</summary>
    /// <exception cref="InvalidOperationException">The result is a success and carries no error.</exception>
    public Error Error =>
        _isSuccess
            ? throw new InvalidOperationException("A successful result carries no error.")
            : _error;

    /// <summary>Creates a successful result.</summary>
    /// <returns>A result with <see cref="IsSuccess"/> set.</returns>
    public static Result Ok() => new(true, default);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The failure reason.</param>
    /// <returns>A result that carries <paramref name="error"/>.</returns>
    public static Result Fail(Error error) => new(false, error);

    /// <inheritdoc />
    public bool Equals(Result other) =>
        _isSuccess == other._isSuccess && EqualityComparer<Error>.Default.Equals(_error, other._error);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Result other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_isSuccess, _error);

    /// <summary>Compares two results for equality.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when both succeed or both carry the same error.</returns>
    public static bool operator ==(Result left, Result right) => left.Equals(right);

    /// <summary>Compares two results for inequality.</summary>
    /// <param name="left">The first result.</param>
    /// <param name="right">The second result.</param>
    /// <returns><see langword="true"/> when the outcomes differ.</returns>
    public static bool operator !=(Result left, Result right) => !left.Equals(right);
}
