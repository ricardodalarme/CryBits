using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>The kind of cell a generated definition form shows for a field.</summary>
public enum DefinitionFieldKind
{
    /// <summary>A plain single-line text value.</summary>
    Text = 0,

    /// <summary>Translated text stored through a localization key.</summary>
    LocalizationText = 1,

    /// <summary>A whole number.</summary>
    Integer = 2,

    /// <summary>A large whole number.</summary>
    LongInteger = 3,

    /// <summary>A true or false check box.</summary>
    Boolean = 4,

    /// <summary>An enum choice.</summary>
    Enum = 5,

    /// <summary>An optional enum, or any other choice with a clear "none" entry.</summary>
    Choice = 6,

    /// <summary>A typed reference to an asset, map, or definition.</summary>
    Reference = 7,

    /// <summary>An immutable list of rows.</summary>
    List = 8,

    /// <summary>A value a list row keeps without showing it.</summary>
    Carried = 100,
}

/// <summary>What catalog a reference field points at.</summary>
public enum DefinitionReferenceKind
{
    /// <summary>Not a reference.</summary>
    None = 0,

    /// <summary>A binary asset.</summary>
    Asset = 1,

    /// <summary>A class definition.</summary>
    Class = 2,

    /// <summary>An item definition.</summary>
    Item = 3,

    /// <summary>An NPC definition.</summary>
    Npc = 4,

    /// <summary>A shop definition.</summary>
    Shop = 5,

    /// <summary>A tileset definition.</summary>
    Tileset = 6,

    /// <summary>A dialogue definition.</summary>
    Dialogue = 7,

    /// <summary>A quest definition.</summary>
    Quest = 8,

    /// <summary>A map definition.</summary>
    Map = 9,

    /// <summary>A definition type a module added.</summary>
    Definition = 10,
}

/// <summary>One column of an editable list field.</summary>
public sealed record DefinitionListColumn
{
    /// <summary>The member name on the row value.</summary>
    public required string Name { get; init; }

    /// <summary>The column header a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The target type of the column value.</summary>
    public Type ValueType { get; init; } = typeof(string);

    /// <summary>The editor kind.</summary>
    public DefinitionFieldKind Kind { get; init; } = DefinitionFieldKind.Text;

    /// <summary>The catalog a reference column points at.</summary>
    public DefinitionReferenceKind ReferenceKind { get; init; }

    /// <summary>The CLR definition type of a reference column.</summary>
    public Type? ReferenceType { get; init; }

    /// <summary>Whether the value may be empty.</summary>
    public bool Optional { get; init; } = true;

    /// <summary>The lowest accepted number, or <see langword="null"/>.</summary>
    public int? Minimum { get; init; }

    /// <summary>The highest accepted number, or <see langword="null"/>.</summary>
    public int? Maximum { get; init; }

    /// <summary>The value a new row starts with.</summary>
    public object? DefaultValue { get; init; }

    /// <summary>Whether the column shows for a row, judged by the value of the row's first column.</summary>
    public Func<object?, bool>? VisibleFor { get; init; }

    /// <summary>The nested row type of a nested list column.</summary>
    public Type? ListRowType { get; init; }

    /// <summary>The columns of a nested list column, or empty when the column is not a nested list.</summary>
    public IReadOnlyList<DefinitionListColumn> NestedColumns { get; init; } = [];

    /// <summary>Reads the column value from a row.</summary>
    public Func<object, object?>? Getter { get; init; }

    /// <summary>Writes the column value onto a row and returns the replacement row.</summary>
    public Func<object, object?, object>? Setter { get; init; }

    internal object? Read(object row) => Getter is not null ? Getter(row) : RecordAccess.GetMember(row, Name);

    internal object Write(object row, object? value) =>
        Setter is not null ? Setter(row, value) : RecordAccess.SetMember(row, Name, value);
}

/// <summary>
/// One editable field of a definition, described independently of the view that renders it.
/// </summary>
public sealed record DefinitionFieldSpec
{
    /// <summary>The stable name used by the property grid and for field lookup.</summary>
    public required string Name { get; init; }

    /// <summary>The row label a game maker reads.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The category that groups the row.</summary>
    public string Category { get; init; } = "General";

    /// <summary>The tooltip that explains the row.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>The target CLR value type of the field.</summary>
    public required Type ValueType { get; init; }

    /// <summary>The editor kind.</summary>
    public required DefinitionFieldKind Kind { get; init; }

    /// <summary>Reads the raw field value from a definition.</summary>
    public required Func<object, object?> Getter { get; init; }

    /// <summary>Replaces the field on a definition and returns the replacement.</summary>
    public required Func<object, object?, object> Setter { get; init; }

    /// <summary>Validation and editor metadata attributes.</summary>
    public IReadOnlyList<Attribute> Attributes { get; init; } = [];

    /// <summary>The catalog a reference field points at.</summary>
    public DefinitionReferenceKind ReferenceKind { get; init; }

    /// <summary>The CLR definition type of a reference field.</summary>
    public Type? ReferenceType { get; init; }

    /// <summary>Whether a reference field may be cleared.</summary>
    public bool OptionalReference { get; init; } = true;

    /// <summary>Whether the field must carry a value before the form is valid.</summary>
    public bool IsRequired { get; init; }

    /// <summary>The localization key prefix this text field writes under.</summary>
    public string? LocalizationPrefix { get; init; }

    /// <summary>The localization key suffix this text field writes under.</summary>
    public string? LocalizationSuffix { get; init; }

    /// <summary>The columns of a list field, or empty when the field is not a list.</summary>
    public IReadOnlyList<DefinitionListColumn> ListColumns { get; init; } = [];

    /// <summary>The row CLR type of a list field.</summary>
    public Type? ListRowType { get; init; }
}

/// <summary>
/// The descriptor of one definition type's form: an ordered list of fields with labels, help, ranges,
/// references and lists.
/// </summary>
public sealed class DefinitionFormSchema
{
    private DefinitionFormSchema(Type definitionType, IReadOnlyList<DefinitionFieldSpec> fields)
    {
        DefinitionType = definitionType;
        Fields = fields;
    }

    /// <summary>The definition type the schema describes.</summary>
    public Type DefinitionType { get; }

    /// <summary>The fields in display order.</summary>
    public IReadOnlyList<DefinitionFieldSpec> Fields { get; }

    /// <summary>Creates a schema from explicit fields.</summary>
    public static DefinitionFormSchema Create(Type definitionType, IEnumerable<DefinitionFieldSpec> fields)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        ArgumentNullException.ThrowIfNull(fields);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<DefinitionFieldSpec>();
        foreach (var field in fields)
        {
            ArgumentNullException.ThrowIfNull(field);
            if (!seen.Add(field.Name))
            {
                throw new ArgumentException(
                    FormattableString.Invariant($"The field '{field.Name}' is described twice."),
                    nameof(fields));
            }

            list.Add(field);
        }

        return new DefinitionFormSchema(definitionType, list);
    }

    /// <summary>Replaces one field in the schema.</summary>
    public DefinitionFormSchema WithField(DefinitionFieldSpec field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var list = Fields.ToList();
        var index = list.FindIndex(existing => string.Equals(existing.Name, field.Name, StringComparison.Ordinal));
        if (index >= 0)
        {
            list[index] = field;
        }
        else
        {
            list.Add(field);
        }

        return new DefinitionFormSchema(DefinitionType, list);
    }

    /// <summary>Removes one field from the schema.</summary>
    public DefinitionFormSchema WithoutField(string name) =>
        new(DefinitionType, [.. Fields.Where(field => !string.Equals(field.Name, name, StringComparison.Ordinal))]);

    /// <summary>Describes a definition type with no editor code by reflecting its public properties.</summary>
    public static DefinitionFormSchema Auto(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        var fields = new List<DefinitionFieldSpec>();
        var prefix = Prefix(definitionType);
        foreach (var property in definitionType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length != 0 ||
                string.Equals(property.Name, "Id", StringComparison.Ordinal))
            {
                continue;
            }

            var first = fields.Count;
            AddProperty(fields, definitionType, property, property.Name, prefix, category: null);
            if (fields.Count == first + 1)
            {
                fields[first] = Annotated(fields[first], property);
            }
        }

        return new DefinitionFormSchema(definitionType, fields);
    }

    // The standard annotations are how a module labels a field without any editor code.
    private static DefinitionFieldSpec Annotated(DefinitionFieldSpec field, PropertyInfo property) =>
        field with
        {
            DisplayName = property.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? field.DisplayName,
            Description = property.GetCustomAttribute<DescriptionAttribute>()?.Description ?? field.Description,
            Attributes = [.. field.Attributes, .. property.GetCustomAttributes<RangeAttribute>()],
        };

    private static string Prefix(Type definitionType)
    {
        var name = definitionType.Name;
        if (name.EndsWith("Definition", StringComparison.Ordinal))
        {
            name = name[..^"Definition".Length];
        }

        return Humanize(name).Replace(' ', '-');
    }

    private static void AddProperty(
        List<DefinitionFieldSpec> fields,
        Type definitionType,
        PropertyInfo property,
        string path,
        string prefix,
        string? category)
    {
        var type = property.PropertyType;
        var display = Humanize(property.Name);
        var categoryName = category ?? "General";
        var nullableUnderlying = Nullable.GetUnderlyingType(type);
        var effective = nullableUnderlying ?? type;

        if (effective == typeof(LocalizationKey))
        {
            var required = property.Name == "Name";
            fields.Add(new DefinitionFieldSpec
            {
                Name = path,
                DisplayName = display,
                Category = categoryName,
                Description = $"{display} text; the editor creates the localization key.",
                ValueType = type,
                Kind = DefinitionFieldKind.LocalizationText,
                Getter = record => RecordAccess.GetPath(record, path),
                Setter = (record, value) => RecordAccess.SetPath(record, path, value),
                IsRequired = required,
                LocalizationPrefix = prefix,
                LocalizationSuffix = property.Name.ToLowerInvariant(),
            });
            return;
        }

        if (effective == typeof(LookTint))
        {
            fields.Add(new DefinitionFieldSpec
            {
                Name = path,
                DisplayName = display,
                Category = categoryName,
                Description = "A colour as #rrggbb, or #rrggbbaa to let some through.",
                ValueType = typeof(string),
                Kind = DefinitionFieldKind.Text,
                Getter = record => LookFormFields.FormatTint((LookTint?)RecordAccess.GetPath(record, path)),
                Setter = (record, value) => RecordAccess.SetPath(
                    record,
                    path,
                    LookFormFields.ParseTint(value as string)
                        ?? (nullableUnderlying is null ? throw new ArgumentException($"{display} needs a colour.") : (LookTint?)null)),
                IsRequired = nullableUnderlying is null,
            });
            return;
        }

        if (effective == typeof(string))
        {
            fields.Add(new DefinitionFieldSpec
            {
                Name = path,
                DisplayName = display,
                Category = categoryName,
                ValueType = type,
                Kind = DefinitionFieldKind.Text,
                Getter = record => RecordAccess.GetPath(record, path),
                Setter = (record, value) => RecordAccess.SetPath(record, path, value),
                IsRequired = property.Name == "Name",
            });
            return;
        }

        if (effective == typeof(bool))
        {
            fields.Add(Scalar(DefinitionFieldKind.Boolean, type, display, path, categoryName));
            return;
        }

        if (effective == typeof(int))
        {
            fields.Add(Scalar(DefinitionFieldKind.Integer, type, display, path, categoryName));
            return;
        }

        if (effective == typeof(long))
        {
            fields.Add(Scalar(DefinitionFieldKind.LongInteger, type, display, path, categoryName));
            return;
        }

        if (effective.IsEnum)
        {
            fields.Add(new DefinitionFieldSpec
            {
                Name = path,
                DisplayName = display,
                Category = categoryName,
                ValueType = type,
                Kind = nullableUnderlying is null ? DefinitionFieldKind.Enum : DefinitionFieldKind.Choice,
                Getter = record => RecordAccess.GetPath(record, path),
                Setter = (record, value) => RecordAccess.SetPath(record, path, value),
            });
            return;
        }

        if (effective == typeof(AssetId))
        {
            fields.Add(Reference(DefinitionReferenceKind.Asset, null, type, display, path, categoryName, nullableUnderlying is not null));
            return;
        }

        if (effective == typeof(MapId))
        {
            fields.Add(Reference(DefinitionReferenceKind.Map, null, type, display, path, categoryName, nullableUnderlying is not null));
            return;
        }

        if (effective.IsGenericType && effective.GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            var target = effective.GetGenericArguments()[0];
            fields.Add(Reference(KindOf(target), target, type, display, path, categoryName, nullableUnderlying is not null));
            return;
        }

        if (effective.IsGenericType && effective.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            fields.Add(AutoList(effective.GetGenericArguments()[0], display, path, categoryName));
            return;
        }

        if (IsNestedRecord(effective))
        {
            var nestedCategory = category ?? display;
            foreach (var nested in effective.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (nested.GetIndexParameters().Length == 0)
                {
                    AddProperty(fields, definitionType, nested, $"{path}.{nested.Name}", prefix, nestedCategory);
                }
            }
        }
    }

    private static DefinitionFieldSpec Scalar(
        DefinitionFieldKind kind,
        Type valueType,
        string display,
        string path,
        string category) =>
        new()
        {
            Name = path,
            DisplayName = display,
            Category = category,
            ValueType = valueType,
            Kind = kind,
            Getter = record => RecordAccess.GetPath(record, path),
            Setter = (record, value) => RecordAccess.SetPath(record, path, value),
        };

    private static DefinitionFieldSpec Reference(
        DefinitionReferenceKind referenceKind,
        Type? referenceType,
        Type valueType,
        string display,
        string path,
        string category,
        bool optional) =>
        new()
        {
            Name = path,
            DisplayName = display,
            Category = category,
            ValueType = valueType,
            Kind = DefinitionFieldKind.Reference,
            ReferenceKind = referenceKind,
            ReferenceType = referenceType,
            OptionalReference = optional,
            Getter = record => RecordAccess.GetPath(record, path),
            Setter = (record, value) => RecordAccess.SetPath(record, path, value),
        };

    private static DefinitionFieldSpec AutoList(Type elementType, string display, string path, string category)
    {
        var columns = new List<DefinitionListColumn>();
        foreach (var property in elementType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            var type = property.PropertyType;
            var nullable = Nullable.GetUnderlyingType(type);
            var effective = nullable ?? type;
            if (effective == typeof(LocalizationKey))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.LocalizationText,
                });
            }
            else if (effective == typeof(string))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.Text,
                });
            }
            else if (effective == typeof(int))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.Integer,
                });
            }
            else if (effective == typeof(long))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.LongInteger,
                });
            }
            else if (effective == typeof(bool))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.Boolean,
                });
            }
            else if (effective.IsEnum)
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = nullable is null ? DefinitionFieldKind.Enum : DefinitionFieldKind.Choice,
                    Optional = nullable is not null,
                });
            }
            else if (effective == typeof(AssetId))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Asset,
                    Optional = nullable is not null,
                });
            }
            else if (effective == typeof(MapId))
            {
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Map,
                    Optional = nullable is not null,
                });
            }
            else if (effective.IsGenericType && effective.GetGenericTypeDefinition() == typeof(ContentId<>))
            {
                var target = effective.GetGenericArguments()[0];
                columns.Add(new DefinitionListColumn
                {
                    Name = property.Name,
                    DisplayName = Humanize(property.Name),
                    ValueType = type,
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = KindOf(target),
                    ReferenceType = target,
                    Optional = nullable is not null,
                });
            }
        }

        DefinitionListColumn[] list = [.. columns];

        return new DefinitionFieldSpec
        {
            Name = path,
            DisplayName = display,
            Category = category,
            Description = $"{display} rows.",
            ValueType = typeof(ImmutableArray<>).MakeGenericType(elementType),
            Kind = DefinitionFieldKind.List,
            ListRowType = elementType,
            ListColumns = list,
            Getter = record => RecordAccess.GetPath(record, path),
            Setter = (record, value) =>
            {
                var rows = value switch
                {
                    IReadOnlyList<object> objects => objects,
                    System.Collections.IEnumerable enumerable => [.. enumerable.Cast<object>()],
                    _ => [],
                };
                return RecordAccess.SetPath(record, path, RecordAccess.CreateImmutableArray(elementType, rows));
            },
        };
    }

    private static DefinitionReferenceKind KindOf(Type definitionType)
    {
        if (definitionType == typeof(ClassDefinition))
        {
            return DefinitionReferenceKind.Class;
        }

        if (definitionType == typeof(ItemDefinition))
        {
            return DefinitionReferenceKind.Item;
        }

        if (definitionType == typeof(NpcDefinition))
        {
            return DefinitionReferenceKind.Npc;
        }

        if (definitionType == typeof(ShopDefinition))
        {
            return DefinitionReferenceKind.Shop;
        }

        if (definitionType == typeof(TilesetDefinition))
        {
            return DefinitionReferenceKind.Tileset;
        }

        if (definitionType == typeof(DialogueDefinition))
        {
            return DefinitionReferenceKind.Dialogue;
        }

        if (definitionType == typeof(QuestDefinition))
        {
            return DefinitionReferenceKind.Quest;
        }

        return DefinitionReferenceKind.Definition;
    }

    private static bool IsNestedRecord(Type type) =>
        !type.IsPrimitive &&
        !type.IsEnum &&
        type != typeof(string) &&
        type != typeof(decimal) &&
        type != typeof(DateTime) &&
        type.IsValueType &&
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Length > 0;

    /// <summary>Formats a member name as words a game maker reads.</summary>
    public static string Humanize(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        var builder = new System.Text.StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var letter = name[i];
            if (i > 0 && char.IsUpper(letter) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
            {
                builder.Append(' ');
            }

            builder.Append(i == 0 ? char.ToUpperInvariant(letter) : letter);
        }

        return builder.ToString();
    }

    /// <summary>Builds a range attribute that accepts whole numbers up to <paramref name="max"/>.</summary>
    public static RangeAttribute Range(long min, long max) =>
        new(typeof(long), min.ToString(CultureInfo.InvariantCulture), max.ToString(CultureInfo.InvariantCulture));
}

/// <summary>Fluent builder for the built-in definition schemas.</summary>
public sealed class DefinitionFormSchemaBuilder<T>
    where T : Definition<T>
{
    private readonly List<DefinitionFieldSpec> _fields = [];

    /// <summary>Adds translated text stored through a localization key.</summary>
    public DefinitionFormSchemaBuilder<T> Localized(
        string name,
        string display,
        string category,
        string description,
        Func<T, LocalizationKey?> getter,
        Func<T, LocalizationKey?, T> setter,
        string prefix,
        string suffix,
        bool required = false)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(string),
            Kind = DefinitionFieldKind.LocalizationText,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, (LocalizationKey?)value ?? LocalizationKey.Empty),
            IsRequired = required,
            LocalizationPrefix = prefix,
            LocalizationSuffix = suffix,
        });
        return this;
    }

    /// <summary>Adds a plain text field.</summary>
    public DefinitionFormSchemaBuilder<T> Text(
        string name,
        string display,
        string category,
        string description,
        Func<T, string> getter,
        Func<T, string, T> setter,
        bool required = false)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(string),
            Kind = DefinitionFieldKind.Text,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, value as string ?? string.Empty),
            IsRequired = required,
        });
        return this;
    }

    /// <summary>Adds a whole-number field.</summary>
    public DefinitionFormSchemaBuilder<T> Integer(
        string name,
        string display,
        string category,
        string description,
        Func<T, int> getter,
        Func<T, int, T> setter,
        int? minimum = null,
        int? maximum = null)
    {
        var attributes = new List<Attribute>();
        if (minimum is not null || maximum is not null)
        {
            attributes.Add(new RangeAttribute(
                minimum ?? int.MinValue,
                maximum ?? int.MaxValue));
        }

        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(int),
            Kind = DefinitionFieldKind.Integer,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, (int)value!),
            Attributes = attributes,
        });
        return this;
    }

    /// <summary>Adds a long-number field.</summary>
    public DefinitionFormSchemaBuilder<T> Long(
        string name,
        string display,
        string category,
        string description,
        Func<T, long> getter,
        Func<T, long, T> setter,
        long? minimum = null,
        long? maximum = null)
    {
        var attributes = new List<Attribute>();
        if (minimum is not null || maximum is not null)
        {
            attributes.Add(DefinitionFormSchema.Range(
                minimum ?? long.MinValue,
                maximum ?? long.MaxValue));
        }

        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(long),
            Kind = DefinitionFieldKind.LongInteger,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, (long)value!),
            Attributes = attributes,
        });
        return this;
    }

    /// <summary>Adds a true/false field.</summary>
    public DefinitionFormSchemaBuilder<T> Boolean(
        string name,
        string display,
        string category,
        string description,
        Func<T, bool> getter,
        Func<T, bool, T> setter)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(bool),
            Kind = DefinitionFieldKind.Boolean,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, value is bool flag && flag),
        });
        return this;
    }

    /// <summary>Adds an enum choice field.</summary>
    public DefinitionFormSchemaBuilder<T> Enum<TEnum>(
        string name,
        string display,
        string category,
        string description,
        Func<T, TEnum> getter,
        Func<T, TEnum, T> setter)
        where TEnum : struct, Enum
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(TEnum),
            Kind = DefinitionFieldKind.Enum,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, (TEnum)value!),
        });
        return this;
    }

    /// <summary>Adds an optional enum choice field with a clear entry.</summary>
    public DefinitionFormSchemaBuilder<T> OptionalEnum<TEnum>(
        string name,
        string display,
        string category,
        string description,
        Func<T, TEnum?> getter,
        Func<T, TEnum?, T> setter)
        where TEnum : struct, Enum
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(TEnum?),
            Kind = DefinitionFieldKind.Choice,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, value is null ? null : (TEnum)value),
            OptionalReference = true,
        });
        return this;
    }

    /// <summary>Adds a required asset reference.</summary>
    public DefinitionFormSchemaBuilder<T> Asset(
        string name,
        string display,
        string category,
        string description,
        Func<T, AssetId> getter,
        Func<T, AssetId, T> setter)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(AssetId),
            Kind = DefinitionFieldKind.Reference,
            ReferenceKind = DefinitionReferenceKind.Asset,
            OptionalReference = false,
            IsRequired = true,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, (AssetId)value!),
        });
        return this;
    }

    /// <summary>Adds an optional asset reference.</summary>
    public DefinitionFormSchemaBuilder<T> OptionalAsset(
        string name,
        string display,
        string category,
        string description,
        Func<T, AssetId?> getter,
        Func<T, AssetId?, T> setter)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(AssetId?),
            Kind = DefinitionFieldKind.Reference,
            ReferenceKind = DefinitionReferenceKind.Asset,
            OptionalReference = true,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, value is null ? null : (AssetId)value),
        });
        return this;
    }

    /// <summary>Adds a required map reference.</summary>
    public DefinitionFormSchemaBuilder<T> Map(
        string name,
        string display,
        string category,
        string description,
        Func<T, MapId> getter,
        Func<T, MapId, T> setter)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(MapId),
            Kind = DefinitionFieldKind.Reference,
            ReferenceKind = DefinitionReferenceKind.Map,
            OptionalReference = false,
            IsRequired = true,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, (MapId)value!),
        });
        return this;
    }

    /// <summary>Adds an optional reference to another definition type.</summary>
    public DefinitionFormSchemaBuilder<T> OptionalContent<TOther>(
        string name,
        string display,
        string category,
        string description,
        Func<T, ContentId<TOther>?> getter,
        Func<T, ContentId<TOther>?, T> setter)
        where TOther : Definition<TOther>
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(ContentId<TOther>?),
            Kind = DefinitionFieldKind.Reference,
            ReferenceKind = KindOf(typeof(TOther)),
            ReferenceType = typeof(TOther),
            OptionalReference = true,
            Getter = record => getter((T)record),
            Setter = (record, value) => setter((T)record, value is null ? null : (ContentId<TOther>)value),
        });
        return this;
    }

    /// <summary>Adds a list field.</summary>
    public DefinitionFormSchemaBuilder<T> List<TElement>(
        string name,
        string display,
        string category,
        string description,
        Func<T, ImmutableArray<TElement>> getter,
        Func<T, ImmutableArray<TElement>, T> setter,
        params DefinitionListColumn[] columns)
    {
        _fields.Add(new DefinitionFieldSpec
        {
            Name = name,
            DisplayName = display,
            Category = category,
            Description = description,
            ValueType = typeof(ImmutableArray<TElement>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(TElement),
            ListColumns = columns,
            Getter = record => getter((T)record),
            Setter = (record, value) =>
            {
                var rows = value switch
                {
                    IReadOnlyList<object> objects => objects,
                    System.Collections.IEnumerable enumerable => [.. enumerable.Cast<object>()],
                    _ => [],
                };
                var typed = ImmutableArray.CreateBuilder<TElement>(rows.Count);
                foreach (var row in rows)
                {
                    typed.Add((TElement)row);
                }

                return setter((T)record, typed.ToImmutable());
            },
        });
        return this;
    }

    /// <summary>Adds an explicit custom field.</summary>
    public DefinitionFormSchemaBuilder<T> Custom(DefinitionFieldSpec field)
    {
        _fields.Add(field);
        return this;
    }

    /// <summary>Builds the schema.</summary>
    public DefinitionFormSchema Build() =>
        DefinitionFormSchema.Create(typeof(T), _fields);

    private static DefinitionReferenceKind KindOf(Type definitionType)
    {
        if (definitionType == typeof(ClassDefinition))
        {
            return DefinitionReferenceKind.Class;
        }

        if (definitionType == typeof(ItemDefinition))
        {
            return DefinitionReferenceKind.Item;
        }

        if (definitionType == typeof(NpcDefinition))
        {
            return DefinitionReferenceKind.Npc;
        }

        if (definitionType == typeof(ShopDefinition))
        {
            return DefinitionReferenceKind.Shop;
        }

        if (definitionType == typeof(TilesetDefinition))
        {
            return DefinitionReferenceKind.Tileset;
        }

        if (definitionType == typeof(DialogueDefinition))
        {
            return DefinitionReferenceKind.Dialogue;
        }

        if (definitionType == typeof(QuestDefinition))
        {
            return DefinitionReferenceKind.Quest;
        }

        return DefinitionReferenceKind.Definition;
    }
}
