using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using CryBits.Core.Ids;

namespace CryBits.Content.Assets;

/// <summary>
/// An immutable lookup of <see cref="AssetDescriptor"/> values by identity.
/// </summary>
/// <remarks>
/// The catalog copies its input, rejects duplicate identities, and exposes entries in identity order
/// so iteration is deterministic across processes. It performs no I/O and holds no mutable state.
/// </remarks>
public sealed class AssetCatalog
{
    private readonly AssetDescriptor[] _sorted;
    private readonly ReadOnlyCollection<AssetDescriptor> _items;
    private readonly Dictionary<AssetId, AssetDescriptor> _byId;

    /// <summary>Creates a catalog from a sequence of asset descriptors.</summary>
    /// <param name="assets">The descriptors to index. The sequence is copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="assets"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The sequence contains a <see langword="null"/> entry or two descriptors with the same identity.
    /// </exception>
    public AssetCatalog(IEnumerable<AssetDescriptor> assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        var buffer = new List<AssetDescriptor>();
        foreach (var asset in assets)
        {
            if (asset is null)
            {
                throw new ArgumentException("An asset catalog cannot contain null entries.", nameof(assets));
            }

            buffer.Add(asset);
        }

        var sorted = buffer.ToArray();
        Array.Sort(sorted, static (left, right) => left.Id.CompareTo(right.Id));

        var byId = new Dictionary<AssetId, AssetDescriptor>(sorted.Length);
        for (var i = 0; i < sorted.Length; i++)
        {
            var asset = sorted[i];
            if (i > 0 && sorted[i - 1].Id == asset.Id)
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"Duplicate asset id '{asset.Id.Value:D}'."),
                    nameof(assets)
                );
            }

            byId.Add(asset.Id, asset);
        }

        _sorted = sorted;
        _items = Array.AsReadOnly(sorted);
        _byId = byId;
    }

    /// <summary>A catalog with no assets.</summary>
    public static AssetCatalog Empty { get; } = new([]);

    /// <summary>The number of assets in the catalog.</summary>
    public int Count => _sorted.Length;

    /// <summary>The descriptors in ascending identity order.</summary>
    public ReadOnlySpan<AssetDescriptor> All => _sorted;

    /// <summary>The descriptors in ascending identity order as a read-only list.</summary>
    /// <remarks>
    /// This is the ergonomic surface for consumers that need an <see cref="IReadOnlyList{T}"/>. It
    /// exposes the same order as <see cref="All"/>.
    /// </remarks>
    public IReadOnlyList<AssetDescriptor> Items => _items;

    /// <summary>Gets one asset descriptor by identity.</summary>
    /// <param name="id">The asset identity to look up.</param>
    /// <returns>The matching descriptor.</returns>
    /// <exception cref="KeyNotFoundException">No descriptor has the requested identity.</exception>
    public AssetDescriptor Get(AssetId id) =>
        _byId.TryGetValue(id, out var asset)
            ? asset
            : throw new KeyNotFoundException(
                FormattableString.Invariant($"No asset with id '{id.Value:D}' exists in the catalog.")
            );

    /// <summary>Attempts to get one asset descriptor by identity.</summary>
    /// <param name="id">The asset identity to look up.</param>
    /// <param name="descriptor">The matching descriptor, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> when the identity exists.</returns>
    public bool TryGet(AssetId id, [MaybeNullWhen(false)] out AssetDescriptor descriptor) =>
        _byId.TryGetValue(id, out descriptor);
}
