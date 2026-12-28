using System.ComponentModel;

namespace CryBits.Editor.Panels.Properties;

/// <summary>
/// Adapts one immutable record to the Avalonia property grid through
/// <see cref="ICustomTypeDescriptor"/>.
/// </summary>
/// <remarks>
/// The adapter contains no knowledge of maps, definitions or any other content type. A module supplies
/// <see cref="PropertyGridField"/> values whose setters create typed workspace edits and return the
/// replacement record. Reading always returns the current record; writing replaces
/// <see cref="Value"/> only after the setter accepts the change, so the previous record is never
/// mutated.
/// </remarks>
public sealed class ImmutableRecordAdapter : ICustomTypeDescriptor
{
    private readonly PropertyDescriptorCollection _properties;

    /// <summary>Creates an adapter over an immutable value and its fields.</summary>
    /// <param name="value">The current immutable record.</param>
    /// <param name="fields">The editable fields, in display order.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A field name is blank or repeated.</exception>
    public ImmutableRecordAdapter(object value, IEnumerable<PropertyGridField> fields)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(fields);

        Value = value;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var descriptors = new List<PropertyDescriptor>();
        foreach (var field in fields)
        {
            ArgumentNullException.ThrowIfNull(field);
            ArgumentException.ThrowIfNullOrWhiteSpace(field.Name);
            if (!seen.Add(field.Name))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The property '{field.Name}' is described twice."),
                    nameof(fields)
                );
            }

            descriptors.Add(new FieldDescriptor(field));
        }

        _properties = new PropertyDescriptorCollection([.. descriptors], readOnly: true);
    }

    /// <summary>The immutable record the grid currently shows.</summary>
    public object Value { get; private set; }

    /// <summary>Replaces the record the grid reads without raising an edit.</summary>
    /// <param name="value">The current immutable record.</param>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    public void UpdateValue(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
    }

    /// <inheritdoc />
    public PropertyDescriptorCollection GetProperties() => _properties;

    /// <inheritdoc />
    public PropertyDescriptorCollection GetProperties(Attribute[]? attributes) => _properties;

    /// <inheritdoc />
    public AttributeCollection GetAttributes() => AttributeCollection.Empty;

    /// <inheritdoc />
    public string GetClassName() => nameof(ImmutableRecordAdapter);

    /// <inheritdoc />
    public string? GetComponentName() => null;

    /// <inheritdoc />
    public TypeConverter? GetConverter() => null;

    /// <inheritdoc />
    public EventDescriptor? GetDefaultEvent() => null;

    /// <inheritdoc />
    public PropertyDescriptor? GetDefaultProperty() => null;

    /// <inheritdoc />
    public object? GetEditor(Type editorBaseType) => null;

    /// <inheritdoc />
    public EventDescriptorCollection GetEvents() => EventDescriptorCollection.Empty;

    /// <inheritdoc />
    public EventDescriptorCollection GetEvents(Attribute[]? attributes) => EventDescriptorCollection.Empty;

    /// <inheritdoc />
    public object GetPropertyOwner(PropertyDescriptor? pd) => this;

    private sealed class FieldDescriptor : PropertyDescriptor, IImmutablePropertyDescriptor
    {
        public FieldDescriptor(PropertyGridField field)
            : base(field.Name, BuildAttributes(field))
        {
            Field = field;
        }

        public PropertyGridField Field { get; }

        public override Type ComponentType => typeof(ImmutableRecordAdapter);

        public override bool IsReadOnly => Field.Setter is null;

        public override Type PropertyType => Field.ValueType;

        public override string DisplayName => Field.DisplayName;

        public override string Description => Field.Description;

        public override string Category => Field.Category;

        public override bool CanResetValue(object component) => false;

        public override object? GetValue(object? component)
        {
            var adapter = RequireAdapter(component);
            return Field.Getter(adapter.Value);
        }

        public override void ResetValue(object component) =>
            throw new NotSupportedException("An immutable record cannot reset a property in place.");

        public override void SetValue(object? component, object? value)
        {
            var adapter = RequireAdapter(component);
            if (Field.Setter is null)
            {
                throw new NotSupportedException(
                    FormattableString.Invariant($"The property '{Field.DisplayName}' is read-only.")
                );
            }

            var next = Field.Setter(adapter.Value, value)
                ?? throw new InvalidOperationException(
                    FormattableString.Invariant($"The setter for '{Field.DisplayName}' returned no record.")
                );
            adapter.UpdateValue(next);
        }

        public override bool ShouldSerializeValue(object component) => true;

        private static ImmutableRecordAdapter RequireAdapter(object? component) =>
            component as ImmutableRecordAdapter
            ?? throw new ArgumentException(
                "An immutable property descriptor edits only its " + nameof(ImmutableRecordAdapter) + ".",
                nameof(component)
            );

        private static Attribute[] BuildAttributes(PropertyGridField field)
        {
            var attributes = new List<Attribute>();
            if (!string.IsNullOrEmpty(field.Category))
            {
                attributes.Add(new CategoryAttribute(field.Category));
            }

            attributes.Add(new DisplayNameAttribute(field.DisplayName));
            if (!string.IsNullOrEmpty(field.Description))
            {
                attributes.Add(new DescriptionAttribute(field.Description));
            }

            foreach (var attribute in field.Attributes)
            {
                if (attribute is not DisplayNameAttribute and not CategoryAttribute and not DescriptionAttribute)
                {
                    attributes.Add(attribute);
                }
            }

            return [.. attributes];
        }
    }
}

/// <summary>Lets a cell editor read the field behind an adapter descriptor.</summary>
internal interface IImmutablePropertyDescriptor
{
    /// <summary>The field description.</summary>
    PropertyGridField Field { get; }
}
