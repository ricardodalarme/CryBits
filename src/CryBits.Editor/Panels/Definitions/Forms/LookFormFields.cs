using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// Builds the editable columns for class look choices and equipment appearance overrides.
/// </summary>
/// <remarks>
/// A look is a list of ordered layers; each layer carries its role, sheet, optional tint, order and
/// optional per-direction order. The columns reuse the generated list editor, including nested layer
/// rows, so a save preserves every field the content compiler understands.
/// </remarks>
internal static class LookFormFields
{
    /// <summary>The columns of one class look row.</summary>
    internal static DefinitionListColumn[] LookColumns() =>
        [
            new DefinitionListColumn
            {
                Name = "Id",
                DisplayName = "Id",
                ValueType = typeof(string),
                Kind = DefinitionFieldKind.Text,
                Optional = true,
                Getter = static row => ((LookDefinition)row).Id.Value.ToString("D"),
                Setter = static (row, value) =>
                {
                    var text = value as string;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        return row;
                    }

                    if (!Guid.TryParse(text.Trim(), out var id) || id == Guid.Empty)
                    {
                        throw new ArgumentException("A look id must be a non-empty UUID.");
                    }

                    return ((LookDefinition)row) with
                    {
                        Id = new ContentId<LookDefinition>(id),
                    };
                },
            },
            new DefinitionListColumn
            {
                Name = "Name",
                DisplayName = "Name",
                ValueType = typeof(LocalizationKey),
                Kind = DefinitionFieldKind.LocalizationText,
                Optional = false,
            },
            new DefinitionListColumn
            {
                Name = "Layers",
                DisplayName = "Layers",
                ValueType = typeof(ImmutableArray<LookLayer>),
                Kind = DefinitionFieldKind.List,
                ListRowType = typeof(LookLayer),
                NestedColumns = LayerColumns(),
            },
        ];

    /// <summary>The columns of one look layer row.</summary>
    internal static DefinitionListColumn[] LayerColumns() =>
        [
            new DefinitionListColumn
            {
                Name = "Role",
                DisplayName = "Role",
                ValueType = typeof(LookLayerRole),
                Kind = DefinitionFieldKind.Enum,
                Optional = false,
            },
            new DefinitionListColumn
            {
                Name = "Sheet",
                DisplayName = "Sheet",
                ValueType = typeof(AssetId),
                Kind = DefinitionFieldKind.Reference,
                ReferenceKind = DefinitionReferenceKind.Asset,
                Assets = AssetFamily.Image,
                Optional = false,
            },
            new DefinitionListColumn
            {
                Name = "Order",
                DisplayName = "Order",
                ValueType = typeof(int),
                Kind = DefinitionFieldKind.Integer,
                Optional = false,
                DefaultValue = 0,
            },
            new DefinitionListColumn
            {
                Name = "Tint",
                ColorAlpha = true,
                DisplayName = "Tint",
                ValueType = typeof(string),
                Kind = DefinitionFieldKind.Text,
                Optional = true,
                Getter = static row => FormatTint(((LookLayer)row).Tint),
                Setter = static (row, value) => ((LookLayer)row) with { Tint = ParseTint(value as string) },
            },
            new DefinitionListColumn
            {
                Name = "DirectionOrder",
                DisplayName = "Direction order",
                ValueType = typeof(string),
                Kind = DefinitionFieldKind.Text,
                Optional = true,
                Getter = static row => FormatDirectionOrder(((LookLayer)row).DirectionOrder),
                Setter = static (row, value) =>
                    ((LookLayer)row) with
                    {
                        DirectionOrder = ParseDirectionOrder(value as string),
                    },
            },
            new DefinitionListColumn
            {
                Name = "HeldAt",
                DisplayName = "Held at",
                ValueType = typeof(AnchorPoint),
                Kind = DefinitionFieldKind.Enum,
                Optional = false,
                DefaultValue = AnchorPoint.None,
            },
        ];

    /// <summary>Formats a tint as <c>#RRGGBBAA</c>, or empty when absent.</summary>
    internal static string FormatTint(LookTint? tint) =>
        tint is { } colour
            ? FormattableString.Invariant($"#{colour.R:x2}{colour.G:x2}{colour.B:x2}{colour.A:x2}")
            : string.Empty;

    /// <summary>Parses a <c>#RRGGBB</c> or <c>#RRGGBBAA</c> tint, or empty for no tint.</summary>
    internal static LookTint? ParseTint(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed.StartsWith('#', StringComparison.Ordinal))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length == 6)
        {
            trimmed += "ff";
        }

        if (
            trimmed.Length != 8
            || !uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
        )
        {
            throw new ArgumentException("A tint must be #RRGGBB or #RRGGBBAA.");
        }

        return new LookTint((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>Formats a per-direction order list as four comma-separated integers, or empty.</summary>
    internal static string FormatDirectionOrder(ImmutableArray<int> order) =>
        order.IsDefaultOrEmpty
            ? string.Empty
            : string.Join(',', order.Select(static value => value.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Parses four comma- or space-separated integers for up, right, down and left.</summary>
    internal static ImmutableArray<int> ParseDirectionOrder(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return [];
        }

        var parts = trimmed.Split(
            [',', ' ', ';'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (parts.Length != 4)
        {
            throw new ArgumentException("A direction order needs four numbers: up, right, down and left.");
        }

        var order = ImmutableArray.CreateBuilder<int>(4);
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                throw new ArgumentException("Every direction order entry must be a whole number.");
            }

            order.Add(value);
        }

        return order.MoveToImmutable();
    }
}
