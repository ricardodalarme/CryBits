using CryBits.Content.Assets;
using CryBits.Core.Ids;
using System.Collections.Immutable;

namespace CryBits.Content.Definitions;

/// <summary>The role a layer plays in a character look.</summary>
/// <remarks>
/// Roles identify layers across looks and equipment. A helmet can hide the hair role, and an equipped
/// weapon adds a layer with the weapon role, without either side knowing the other's sheet.
/// </remarks>
public enum LookLayerRole : byte
{
    /// <summary>The body or base sprite.</summary>
    Body = 0,

    /// <summary>Hair drawn over the body.</summary>
    Hair = 1,

    /// <summary>Clothes drawn over the body.</summary>
    Clothes = 2,

    /// <summary>Chest armor.</summary>
    Armor = 3,

    /// <summary>A helmet or hat.</summary>
    Helmet = 4,

    /// <summary>A held or worn weapon.</summary>
    Weapon = 5,

    /// <summary>A shield or off-hand item.</summary>
    Shield = 6,

    /// <summary>Boots.</summary>
    Boots = 7,

    /// <summary>An accessory or pendant.</summary>
    Accessory = 8,

    /// <summary>Any other overlay layer.</summary>
    Extra = 9,
}

/// <summary>
/// A colour multiplied into one look layer.
/// </summary>
/// <remarks>
/// The value is unpremultiplied RGBA, matching the draw list's colour representation. White with full
/// alpha is the identity tint.
/// </remarks>
/// <param name="R">The red channel.</param>
/// <param name="G">The green channel.</param>
/// <param name="B">The blue channel.</param>
/// <param name="A">The alpha channel; zero is fully transparent.</param>
public readonly record struct LookTint(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>Opaque white, the identity tint.</summary>
    public static readonly LookTint White = new(255, 255, 255, 255);
}

/// <summary>
/// One ordered layer of a character look.
/// </summary>
/// <remarks>
/// Every layer sheet must share the character frame layout so the same animation frame index resolves
/// on every layer. <see cref="Order"/> places the layer among the others; <see cref="DirectionOrder"/>
/// optionally overrides that order for the four cardinal facings, in the order up, right, down, left.
/// </remarks>
public sealed record LookLayer
{
    private readonly ImmutableArray<int> _directionOrder = [];

    /// <summary>The role of the layer.</summary>
    public required LookLayerRole Role { get; init; }

    /// <summary>The sprite sheet asset drawn by the layer.</summary>
    public required AssetId Sheet { get; init; }

    /// <summary>The colour multiplied into the layer, or <see langword="null"/> for no tint.</summary>
    public LookTint? Tint { get; init; }

    /// <summary>
    /// Where the layer is held. <see cref="AnchorPoint.None"/> draws it picture by picture over the body;
    /// otherwise it follows the body's hand or head, so one picture is enough for a weapon or a hat.
    /// </summary>
    public AnchorPoint HeldAt { get; init; }

    /// <summary>The sort order of the layer; lower values draw first.</summary>
    public int Order { get; init; }

    /// <summary>
    /// Optional per-direction sort orders, one each for up, right, down and left, or empty to use
    /// <see cref="Order"/> for every facing.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The array is non-empty and does not hold exactly four entries.
    /// </exception>
    public ImmutableArray<int> DirectionOrder
    {
        get => _directionOrder;
        init
        {
            if (!value.IsDefaultOrEmpty && value.Length != 4)
            {
                throw new ArgumentException(
                    "A look layer direction order must have exactly four entries: up, right, down and left.",
                    nameof(DirectionOrder));
            }

            _directionOrder = ContentArrays.Normalize(value);
        }
    }

    /// <summary>Gets the sort order of this layer for one facing direction.</summary>
    /// <param name="direction">The facing direction; <see cref="Core.Math.Direction.None"/> uses down.</param>
    /// <returns>The per-direction order when declared, otherwise <see cref="Order"/>.</returns>
    public int OrderFor(Core.Math.Direction direction)
    {
        if (DirectionOrder.IsEmpty)
        {
            return Order;
        }

        var index = direction switch
        {
            Core.Math.Direction.Up => 0,
            Core.Math.Direction.Right => 1,
            Core.Math.Direction.Left => 3,
            _ => 2,
        };

        return DirectionOrder[index];
    }
}

/// <summary>
/// A character look: an ordered stack of layers such as body, hair, clothes and weapon.
/// </summary>
/// <remarks>
/// A class offers the looks its players may choose when creating a character. The look's identity is
/// stored on the character and replicated in its appearance, so the client resolves the layers from
/// content instead of receiving frames.
/// </remarks>
public sealed record LookDefinition : Definition<LookDefinition>
{
    private readonly ImmutableArray<LookLayer> _layers = [];

    /// <summary>The ordered layers of the look.</summary>
    public ImmutableArray<LookLayer> Layers
    {
        get => _layers;
        init => _layers = ContentArrays.Normalize(value);
    }
}

/// <summary>
/// The layers an equipped item adds and the roles it hides.
/// </summary>
/// <remarks>
/// Equipment is applied after the character's look: hidden roles are removed first, then the added
/// layers are merged and sorted with the remaining layers. Applying equipment in slot order keeps the
/// result deterministic when two items touch the same role.
/// </remarks>
public sealed record ItemAppearance
{
    private readonly ImmutableArray<LookLayer> _addLayers = [];
    private readonly ImmutableArray<LookLayerRole> _hideRoles = [];

    /// <summary>The layers the item adds while equipped.</summary>
    [Form("Added layers", "The look layers this item adds while equipped.")]
    public ImmutableArray<LookLayer> AddLayers
    {
        get => _addLayers;
        init => _addLayers = ContentArrays.Normalize(value);
    }

    /// <summary>The look roles the item hides while equipped.</summary>
    [Form("Hidden roles", "The look roles this item hides while equipped.", Each = "Role")]
    public ImmutableArray<LookLayerRole> HideRoles
    {
        get => _hideRoles;
        init => _hideRoles = ContentArrays.Normalize(value);
    }
}
