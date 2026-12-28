using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Shows a <see cref="FlagsAttribute"/> enum as one check box per single-bit flag, so a game maker combines
/// flags into one value without the grid rejecting it as an unknown single choice.
/// </summary>
public sealed class FlagsCellEditFactory : AbstractCellEditFactory
{
    /// <inheritdoc />
    public override int ImportPriority => base.ImportPriority + 2000;

    /// <inheritdoc />
    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property is not IImmutablePropertyDescriptor descriptor
            || !IsFlags(descriptor.Field.ValueType))
        {
            return null;
        }

        var control = new FlagsFieldControl(
            descriptor.Field.ValueType,
            descriptor.Field.DisplayName,
            context.Property.GetValue(context.Target));
        control.ValueChanged += (_, _) =>
        {
            var next = control.Value;
            var current = context.Property.GetValue(context.Target);
            if (Equals(current, next))
            {
                DataValidationErrors.ClearErrors(control);
                return;
            }

            try
            {
                SetAndRaise(context, control, next);
                DataValidationErrors.ClearErrors(control);
            }
            catch (ArgumentException exception)
            {
                DataValidationErrors.SetError(control, exception);
            }
        };
        AutomationProperties.SetName(control, context.Property.DisplayName);
        return control;
    }

    /// <inheritdoc />
    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.Property is not IImmutablePropertyDescriptor descriptor
            || !IsFlags(descriptor.Field.ValueType))
        {
            return false;
        }

        ValidateProperty(context.CellEdit!, context.Property, context.Target);
        if (context.CellEdit is not FlagsFieldControl control)
        {
            return false;
        }

        control.SetValue(context.Property.GetValue(context.Target));
        return true;
    }

    /// <summary>Whether a type is an enum whose values combine as flags.</summary>
    /// <param name="type">The candidate type.</param>
    /// <returns><see langword="true"/> when the type is a flags enum.</returns>
    public static bool IsFlags(Type type) =>
        type.IsEnum && type.IsDefined(typeof(FlagsAttribute), inherit: false);
}

/// <summary>
/// The check-box list of one flags enum value. Named composite flags are left out so a check box always
/// maps to one bit and unchecking it clears that bit.
/// </summary>
public sealed class FlagsFieldControl : StackPanel
{
    private readonly Type _enumType;
    private readonly List<(CheckBox Box, ulong Bits)> _boxes = [];
    private bool _updating;
    private object _value;

    /// <summary>Creates the check boxes for the defined single-bit flags of an enum.</summary>
    /// <param name="enumType">The flags enum type.</param>
    /// <param name="displayName">The field label used for automation names.</param>
    /// <param name="value">The initial value.</param>
    public FlagsFieldControl(Type enumType, string displayName, object? value)
    {
        ArgumentNullException.ThrowIfNull(enumType);
        _enumType = enumType;
        _value = Enum.ToObject(enumType, 0);
        Orientation = Orientation.Vertical;
        Spacing = 2;

        foreach (var flag in Enum.GetValues(enumType).Cast<object>())
        {
            var bits = ToBits(flag);
            if (bits == 0 || (bits & (bits - 1)) != 0)
            {
                continue;
            }

            var label = Enum.GetName(enumType, flag) ?? flag.ToString() ?? string.Empty;
            var name = DefinitionFormSchema.Humanize(label);
            var box = new CheckBox { Content = name };
            AutomationProperties.SetName(box, $"{displayName} {name}");
            box.IsCheckedChanged += (_, _) => Commit();
            Children.Add(box);
            _boxes.Add((box, bits));
        }

        SetValue(value);
    }

    /// <summary>Raised when a check box changes the combined value.</summary>
    public event EventHandler? ValueChanged;

    /// <summary>The combined enum value the checked boxes represent.</summary>
    public object Value => _value;

    /// <summary>Sets the check boxes from a combined value without raising <see cref="ValueChanged"/>.</summary>
    /// <param name="value">The new value, or <see langword="null"/> for zero.</param>
    public void SetValue(object? value)
    {
        var bits = value is null ? 0UL : ToBits(value);
        _updating = true;
        try
        {
            foreach (var (box, flagBits) in _boxes)
            {
                box.IsChecked = (bits & flagBits) == flagBits;
            }

            _value = FromBits(_enumType, bits);
        }
        finally
        {
            _updating = false;
        }
    }

    /// <summary>Reads the raw bits of a flags enum value without overflowing on high unsigned bits.</summary>
    /// <param name="value">The enum value.</param>
    /// <returns>The raw bits.</returns>
    internal static ulong ToBits(object value)
    {
        Type underlying = Enum.GetUnderlyingType(value.GetType());
        return Type.GetTypeCode(underlying) switch
        {
            TypeCode.SByte => unchecked((ulong)Convert.ToSByte(value, CultureInfo.InvariantCulture)),
            TypeCode.Int16 => unchecked((ulong)Convert.ToInt16(value, CultureInfo.InvariantCulture)),
            TypeCode.Int32 => unchecked((ulong)Convert.ToInt32(value, CultureInfo.InvariantCulture)),
            TypeCode.Int64 => unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture)),
            TypeCode.Byte => Convert.ToByte(value, CultureInfo.InvariantCulture),
            TypeCode.UInt16 => Convert.ToUInt16(value, CultureInfo.InvariantCulture),
            TypeCode.UInt32 => Convert.ToUInt32(value, CultureInfo.InvariantCulture),
            TypeCode.UInt64 => Convert.ToUInt64(value, CultureInfo.InvariantCulture),
            _ => 0UL,
        };
    }

    /// <summary>Creates the enum value from raw bits of the right underlying width.</summary>
    /// <param name="enumType">The flags enum type.</param>
    /// <param name="bits">The raw bits.</param>
    /// <returns>The enum value.</returns>
    internal static object FromBits(Type enumType, ulong bits)
    {
        Type underlying = Enum.GetUnderlyingType(enumType);
        return Enum.ToObject(
            enumType,
            Type.GetTypeCode(underlying) switch
            {
                TypeCode.SByte => unchecked((sbyte)bits),
                TypeCode.Int16 => unchecked((short)bits),
                TypeCode.Int32 => unchecked((int)bits),
                TypeCode.Int64 => unchecked((long)bits),
                TypeCode.Byte => (byte)bits,
                TypeCode.UInt16 => (ushort)bits,
                TypeCode.UInt32 => (uint)bits,
                TypeCode.UInt64 => bits,
                _ => unchecked((int)bits),
            });
    }

    private void Commit()
    {
        if (_updating)
        {
            return;
        }

        ulong bits = 0;
        foreach (var (box, flagBits) in _boxes)
        {
            if (box.IsChecked == true)
            {
                bits |= flagBits;
            }
        }

        _value = FromBits(_enumType, bits);
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }
}
