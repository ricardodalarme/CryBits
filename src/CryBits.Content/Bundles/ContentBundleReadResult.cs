namespace CryBits.Content.Format.Bundles;

/// <summary>
/// The outcome of reading a bundle: either a validated <see cref="Bundles.ContentBundle"/> or one
/// structured <see cref="Bundles.ContentBundleError"/>.
/// </summary>
/// <param name="Success">Whether the bundle was accepted.</param>
/// <param name="Bundle">The validated bundle when <paramref name="Success"/> is <see langword="true"/>.</param>
/// <param name="Error">The failure when <paramref name="Success"/> is <see langword="false"/>.</param>
/// <remarks>
/// Use <see cref="Ok"/> and <see cref="Fail"/> rather than the primary constructor so the two states
/// stay consistent.
/// </remarks>
public readonly record struct ContentBundleReadResult(
    bool Success,
    ContentBundle? Bundle,
    ContentBundleError? Error)
{
    /// <summary>Creates a successful result.</summary>
    /// <param name="bundle">The validated bundle.</param>
    /// <returns>A result carrying <paramref name="bundle"/> and no error.</returns>
    public static ContentBundleReadResult Ok(ContentBundle bundle) => new(true, bundle, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="error">The failure.</param>
    /// <returns>A result carrying <paramref name="error"/> and no bundle.</returns>
    public static ContentBundleReadResult Fail(ContentBundleError error) => new(false, null, error);

    /// <summary>Returns <see langword="true"/> when the read produced no bundle.</summary>
    public bool IsFailure => !Success;
}
