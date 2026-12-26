namespace CryBits.Content.Catalogs;

/// <summary>
/// The version of the content model described by a <see cref="ContentSnapshot"/>.
/// </summary>
/// <remarks>
/// <para>
/// The version is compared for equality only. It identifies the shape of the content model, not the data
/// itself; a change to the data is a new <see cref="CryBits.Core.Ids.ContentRevision"/>. Nobody edits it:
/// <see cref="Current"/> is a <see cref="ContentFingerprint"/> of the content types, so two branches that
/// each add content merge without a conflict.
/// </para>
/// <para>
/// The value carries no validation of its own so a test or a tool can construct another version.
/// <see cref="ContentSnapshot"/> rejects versions that are not positive, which keeps
/// <see langword="default"/> out of a snapshot.
/// </para>
/// </remarks>
/// <param name="Value">The schema version. Snapshots require a positive value.</param>
public readonly record struct ContentSchemaVersion(int Value)
{
    /// <summary>The schema version produced by the current content model.</summary>
    public static readonly ContentSchemaVersion Current = new(ContentFingerprint.Of(typeof(ContentSnapshot)));
}
