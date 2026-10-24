using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Audio;

/// <summary>
/// A prepared content activation: the audio bytes of a revision, read but not yet loaded into the
/// backend.
/// </summary>
/// <remarks>
/// <para>
/// Preparing a plan is the only part of activation that can run off the owner thread. It reads the
/// encoded bytes of every new or changed sound and music asset and reports nothing to the backend, so
/// a device handle is never created on a worker thread. The owner thread then applies the plan with
/// <see cref="AudioEngine.ApplyContent(AudioContentPlan)"/>.
/// </para>
/// <para>
/// The plan owns the encoded bytes it read. For a revision that changes every track, that is the total
/// size of the changed audio until the plan is applied; a revision that only changes a texture holds
/// nothing. Hosts that must bound memory should prepare and apply one revision at a time, which the
/// engine enforces by serializing activation.
/// </para>
/// <para>
/// A plan belongs to the engine that created it and is applied at most once in practice; applying it
/// again after its handles were loaded collapses to a reuse because the identity and hash still match.
/// </para>
/// </remarks>
public sealed class AudioContentPlan
{
    internal AudioContentPlan(
        AudioEngine owner,
        ContentRevision revision,
        ContentRevision baseRevision,
        ImmutableArray<PlannedAudioAsset> assets,
        ImmutableArray<AudioPrepareMiss> misses,
        ImmutableHashSet<AssetId> presentAssets,
        int reusedCount,
        long encodedByteCount)
    {
        Owner = owner;
        Revision = revision;
        BaseRevision = baseRevision;
        Assets = assets;
        Misses = misses;
        PresentAssets = presentAssets;
        ReusedCount = reusedCount;
        EncodedByteCount = encodedByteCount;
    }

    internal AudioEngine Owner { get; }

    internal ContentRevision BaseRevision { get; }

    /// <summary>The revision this plan activates.</summary>
    public ContentRevision Revision { get; }

    /// <summary>The number of new or changed audio assets the plan carries.</summary>
    public int AssetCount => Assets.Length;

    /// <summary>The number of audio assets of the revision that could not be read.</summary>
    public int MissingCount => Misses.Length;

    /// <summary>The total encoded size of the carried assets, in bytes.</summary>
    public long EncodedByteCount { get; }

    /// <summary>The number of audio assets of the revision that did not need a load.</summary>
    public int ReusedCount { get; }

    internal ImmutableArray<PlannedAudioAsset> Assets { get; }

    internal ImmutableArray<AudioPrepareMiss> Misses { get; }

    internal ImmutableHashSet<AssetId> PresentAssets { get; }
}

/// <summary>One new or changed asset whose encoded bytes were read while preparing a revision.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Kind">The asset kind; always sound or music.</param>
/// <param name="Hash">The content hash of the bytes.</param>
/// <param name="Bytes">The encoded bytes.</param>
internal readonly record struct PlannedAudioAsset(AssetId Id, AssetKind Kind, ContentHash Hash, byte[] Bytes);

/// <summary>One asset of the revision whose bytes could not be read while preparing.</summary>
/// <param name="Code">The stable diagnostic code.</param>
/// <param name="Id">The asset identity.</param>
/// <param name="Message">The human-readable reason.</param>
internal readonly record struct AudioPrepareMiss(string Code, AssetId Id, string Message);
