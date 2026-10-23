namespace CryBits.Protocol.Schema.Model;

/// <summary>An <c>asset_id</c> type reference.</summary>
public sealed class AssetIdTypeReference : TypeReference
{
    /// <summary>Initializes a new asset id type reference.</summary>
    public AssetIdTypeReference()
        : base(TypeReferenceKind.AssetId)
    {
    }
}
