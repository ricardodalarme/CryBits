using System.Buffers.Binary;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Rules;

/// <summary>A colour of the rules; its <see cref="RuleField.Value"/> holds the four channels.</summary>
public sealed class ColorRuleField : RuleField
{
    internal ColorRuleField(RuleSpec spec)
        : base(spec) { }

    /// <summary>The colour as hex text.</summary>
    public string Hex
    {
        get
        {
            var text = LookFormFields.FormatTint(Unpack(Value)).ToUpperInvariant();
            return text.EndsWith("FF", StringComparison.Ordinal) ? text[..7] : text;
        }
        set
        {
            try
            {
                if (LookFormFields.ParseTint(value) is { } tint)
                {
                    Value = Pack(tint);
                }
            }
            catch (ArgumentException)
            {
                // A half typed colour changes nothing.
            }
        }
    }

    internal static int Pack(LookTint tint) => BinaryPrimitives.ReadInt32BigEndian([tint.R, tint.G, tint.B, tint.A]);

    internal static LookTint Unpack(int value) =>
        new((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    internal override void Load(GameRules rules)
    {
        base.Load(rules);
        OnPropertyChanged(nameof(Hex));
    }
}
