using System.Collections;
using System.Collections.Immutable;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.CompilerServices;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// Turns a content record into form fields and list columns. The record says what to show through
/// <see cref="FormAttribute"/>; the type of a member says how it is edited.
/// </summary>
internal static class RecordFields
{
    private static readonly NullabilityInfoContext Nullability = new();

    // One member, wherever it sits in the record.
    private readonly record struct Member(
        PropertyInfo Property,
        FormAttribute? Form,
        string Path,
        string Label,
        string Category,
        string Help,
        Func<object, object?> Get,
        Func<object, object?, object> Set
    );

    internal static IReadOnlyList<DefinitionFieldSpec> Of(Type definitionType, ContentVocabulary? vocabulary = null)
    {
        var rules = vocabulary ?? ContentVocabulary.BuiltIn;
        var type = definitionType.GetCustomAttribute<FormTypeAttribute>();
        var fields = new List<DefinitionFieldSpec>();
        foreach (var property in Editable(definitionType))
        {
            var form = property.GetCustomAttribute<FormAttribute>();
            if (
                property.Name == "Id"
                || form?.Hidden == true
                || (property.Name == "Description" && type is not null && type.DescriptionHelp is null)
            )
            {
                continue;
            }

            var label = Label(property, form, owner: null);
            Add(
                fields,
                definitionType,
                type,
                rules,
                new Member(
                    property,
                    form,
                    property.Name,
                    label,
                    form?.Group ?? "General",
                    Help(property, form),
                    record => property.GetValue(record),
                    (record, value) => RecordAccess.SetMember(record, property.Name, value)
                )
            );
        }

        var groups = type?.Groups ?? [];
        return groups.Length == 0
            ? fields
            :
            [
                .. fields.OrderBy(field =>
                    Array.IndexOf(groups, field.Category) is var at && at < 0 ? groups.Length : at
                ),
            ];
    }

    /// <summary>The columns of a list whose rows are records of the given type.</summary>
    internal static DefinitionListColumn[] Columns(Type rowType, ContentVocabulary? vocabulary = null)
    {
        var rules = vocabulary ?? ContentVocabulary.BuiltIn;
        var cards = rowType.GetCustomAttribute<FormTypeAttribute>()?.Cards == true;
        var blank =
            rowType.IsValueType || rowType.GetConstructor(Type.EmptyTypes) is not null
                ? Activator.CreateInstance(rowType)
                : null;
        var columns = new List<DefinitionListColumn>();
        foreach (var property in Editable(rowType))
        {
            var form = property.GetCustomAttribute<FormAttribute>();
            if (form?.Hidden == true || Column(property, form, blank, rules) is not { } column)
            {
                continue;
            }

            // Many fields: each row is a card instead of one long line.
            if (cards && columns.Count == 0)
            {
                column = column with { VisibleFor = static _ => true };
            }

            // Never shown: the key of a text travels with its row when rows move or are removed.
            if (column.Kind == DefinitionFieldKind.LocalizationText)
            {
                columns.Add(
                    new DefinitionListColumn
                    {
                        Name = column.Name + "Key",
                        DisplayName = column.Name + "Key",
                        Kind = DefinitionFieldKind.Carried,
                        ValueType = typeof(LocalizationKey),
                        DefaultValue = LocalizationKey.Empty,
                        VisibleFor = static _ => false,
                        Getter = row => property.GetValue(row),
                        Setter = (row, key) => RecordAccess.SetMember(row, property.Name, key ?? LocalizationKey.Empty),
                    }
                );
            }

            columns.Add(column);
        }

        return [.. columns];
    }

    // Base members first, so the name leads every form; computed members are not content.
    private static IEnumerable<PropertyInfo> Editable(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(static property =>
                property.GetIndexParameters().Length == 0 && property.SetMethod is { IsPublic: true }
            )
            .OrderBy(static property => Depth(property.DeclaringType!))
            .ThenBy(static property => property.MetadataToken);

    private static int Depth(Type type) => type.BaseType is { } parent ? Depth(parent) + 1 : 0;

    // The standard annotations are how a module labels a field without knowing the editor.
    private static string Label(PropertyInfo property, FormAttribute? form, string? owner) =>
        form is { Label.Length: > 0 }
            ? form.Label
            : property.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName
                ?? (
                    string.IsNullOrEmpty(owner)
                        ? DefinitionFormSchema.Humanize(property.Name)
                        : $"{owner} {DefinitionFormSchema.Humanize(property.Name)}"
                );

    private static string Help(PropertyInfo property, FormAttribute? form) =>
        form is { Help.Length: > 0 }
            ? form.Help
            : property.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;

    private static bool IsNullable(PropertyInfo property)
    {
        if (property.PropertyType.IsValueType)
        {
            return Nullable.GetUnderlyingType(property.PropertyType) is not null;
        }

        lock (Nullability)
        {
            return Nullability.Create(property).ReadState == NullabilityState.Nullable;
        }
    }

    // The colours whose transparency the client and renderer draw; the others are drawn opaque.
    private static bool DrawsAlpha(PropertyInfo property)
    {
        var owner = property.DeclaringType;
        return owner == typeof(NpcDefinition)
            || owner == typeof(VisualEffectPicture)
            || owner == typeof(VisualEffectParticles)
            || owner == typeof(WeatherDefinition)
            || owner == typeof(VisualEffectDefinition) && property.Name == nameof(VisualEffectDefinition.LightColor);
    }

    private static DefinitionFieldSpec Field(in Member member, DefinitionFieldKind kind, Type valueType, string help) =>
        new()
        {
            Name = member.Path,
            DisplayName = member.Label,
            Category = member.Category,
            Description = help,
            ValueType = valueType,
            Kind = kind,
            Getter = member.Get,
            Setter = member.Set,
            Attributes = [.. member.Property.GetCustomAttributes<RangeAttribute>()],
        };

    private static void Add(
        List<DefinitionFieldSpec> fields,
        Type definitionType,
        FormTypeAttribute? type,
        ContentVocabulary vocabulary,
        Member member
    )
    {
        var (property, form, path, label, _, _, get, set) = member;
        var declared = property.PropertyType;
        var effective = Nullable.GetUnderlyingType(declared) ?? declared;
        var nullable = IsNullable(property);
        var required = property.IsDefined(typeof(RequiredMemberAttribute));
        var help = member.Help;

        if (effective == typeof(LocalizationKey))
        {
            var typed = property.Name switch
            {
                "Name" => type?.NameHelp,
                "Description" => type?.DescriptionHelp,
                _ => null,
            };
            fields.Add(
                Field(
                    member,
                    DefinitionFieldKind.LocalizationText,
                    typeof(string),
                    typed ?? (help.Length > 0 ? help : $"{label} text; the editor creates the localization key.")
                ) with
                {
                    Setter = (record, value) => set(record, value ?? LocalizationKey.Empty),
                    IsRequired = property.Name == "Name",
                    LocalizationPrefix = type?.TextKey ?? Prefix(definitionType),
                    LocalizationSuffix = property.Name.ToLowerInvariant(),
                }
            );
        }
        else if (effective == typeof(LookTint))
        {
            var blank =
                Activator.CreateInstance(definitionType) is { } empty && path == property.Name && form is not null
                    ? (LookTint?)property.GetValue(empty)
                    : null;
            fields.Add(
                Field(
                    member,
                    DefinitionFieldKind.Text,
                    typeof(string),
                    help.Length > 0 ? help : "A colour as #rrggbb, or #rrggbbaa to let some through."
                ) with
                {
                    // White leaves a picture as it is, so a tint that is white by default reads as none.
                    Getter = record =>
                        (LookTint?)get(record) is { } tint && !(tint == LookTint.White && blank == LookTint.White)
                            ? LookFormFields.FormatTint(tint)
                            : string.Empty,
                    Setter = (record, value) =>
                        set(
                            record,
                            LookFormFields.ParseTint(value as string)
                                ?? (nullable ? null : blank ?? throw new ArgumentException($"{label} needs a colour."))
                        ),
                    IsRequired = !nullable && form is null,
                    ColorAlpha = DrawsAlpha(property),
                }
            );
        }
        else if (effective == typeof(string))
        {
            var trim = form?.Trim == true || nullable;
            fields.Add(
                Field(member, DefinitionFieldKind.Text, typeof(string), help) with
                {
                    Getter = record => get(record) ?? string.Empty,
                    Setter = (record, value) =>
                    {
                        var text = value as string ?? string.Empty;
                        text = trim ? text.Trim() : text;
                        return set(record, nullable && text.Length == 0 ? null : text);
                    },
                    IsRequired = property.Name == "Name" || (required && form is not null),
                }
            );
        }
        else if (effective == typeof(bool))
        {
            fields.Add(Field(member, DefinitionFieldKind.Boolean, declared, help));
        }
        else if (effective == typeof(int) || effective == typeof(long))
        {
            var spec = Field(
                member,
                effective == typeof(int) ? DefinitionFieldKind.Integer : DefinitionFieldKind.LongInteger,
                effective,
                help
            ) with
            {
                Unit = form?.Unit ?? FormUnit.None,
            };
            if (form is not null && (form.Min != long.MinValue || form.Max != long.MaxValue))
            {
                spec = spec with
                {
                    Attributes =
                        effective == typeof(int)
                            ?
                            [
                                new RangeAttribute(
                                    (int)Math.Max(form.Min, int.MinValue),
                                    (int)Math.Min(form.Max, int.MaxValue)
                                ),
                            ]
                            : [DefinitionFormSchema.Range(form.Min, form.Max)],
                };
            }

            // An optional number whose lowest value is -1 shows -1 for "not set".
            fields.Add(
                nullable && form?.Min == -1
                    ? spec with
                    {
                        Getter = record => get(record) ?? -1,
                        Setter = (record, value) => set(record, value is int number && number >= 0 ? number : null),
                    }
                    : spec
            );
        }
        else if (effective.IsEnum)
        {
            fields.Add(
                Field(
                    member,
                    nullable ? DefinitionFieldKind.Choice
                        : effective.IsDefined(typeof(FlagsAttribute), inherit: false) ? DefinitionFieldKind.Flags
                        : DefinitionFieldKind.Enum,
                    declared,
                    help
                )
            );
        }
        else if (ReferenceTarget(effective) is { } target)
        {
            // An asset or map that a new record may leave empty is optional, although its type is not.
            var emptiable = !nullable && !required && form?.Required != true && effective == typeof(AssetId);
            var spec = Field(member, DefinitionFieldKind.Reference, emptiable ? typeof(AssetId?) : declared, help) with
            {
                ReferenceKind = target.Kind,
                ReferenceType = target.Type,
                Assets = form?.Asset ?? default,
                OptionalReference = nullable || emptiable,
                IsRequired = !nullable && !emptiable,
            };
            fields.Add(
                emptiable
                    ? spec with
                    {
                        Getter = record => get(record) is AssetId { IsEmpty: false } asset ? asset : null,
                        Setter = (record, value) => set(record, value ?? AssetId.Empty),
                    }
                    : spec
            );
        }
        else if (effective.IsGenericType && effective.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            fields.Add(List(member, effective.GetGenericArguments()[0], help, vocabulary));
        }
        else if (effective.IsValueType && Editable(effective).Any())
        {
            // One that may be absent, such as a tile to end on, is switched on first.
            if (nullable)
            {
                AddProfile(fields, definitionType, type, vocabulary, member, effective, help);
            }
            else
            {
                AddNested(fields, definitionType, type, vocabulary, member, effective);
            }
        }
        else if (!effective.IsValueType && effective.IsSealed && effective.GetConstructor(Type.EmptyTypes) is not null)
        {
            AddProfile(fields, definitionType, type, vocabulary, member, effective, help);
        }
    }

    // The members of a record held by value sit in the form beside their owner's.
    private static void AddNested(
        List<DefinitionFieldSpec> fields,
        Type definitionType,
        FormTypeAttribute? type,
        ContentVocabulary vocabulary,
        Member owner,
        Type recordType
    )
    {
        foreach (var property in Editable(recordType))
        {
            var form = property.GetCustomAttribute<FormAttribute>();
            if (form?.Hidden == true)
            {
                continue;
            }

            Add(
                fields,
                definitionType,
                type,
                vocabulary,
                new Member(
                    property,
                    form,
                    $"{owner.Path}.{property.Name}",
                    Label(property, form, owner.Form?.Label),
                    owner.Form?.Group ?? owner.Label,
                    Help(property, form) is { Length: > 0 } own ? own : owner.Help,
                    record => property.GetValue(owner.Get(record)),
                    (record, value) =>
                        owner.Set(record, RecordAccess.SetMember(owner.Get(record)!, property.Name, value))
                )
            );
        }
    }

    // An optional record, such as a weapon's own attack: a switch, then its members.
    private static void AddProfile(
        List<DefinitionFieldSpec> fields,
        Type definitionType,
        FormTypeAttribute? type,
        ContentVocabulary vocabulary,
        Member owner,
        Type recordType,
        string help
    )
    {
        var blank = Activator.CreateInstance(recordType);
        fields.Add(
            Field(owner, DefinitionFieldKind.Boolean, typeof(bool), help) with
            {
                Getter = record => owner.Get(record) is not null,
                Setter = (record, value) => owner.Set(record, value is true ? owner.Get(record) ?? blank : null),
            }
        );

        var nested = new List<DefinitionFieldSpec>();
        AddNested(
            nested,
            definitionType,
            type,
            vocabulary,
            owner with
            {
                Get = record => owner.Get(record) ?? blank,
            },
            recordType
        );

        // A member left at its default does not switch the record on.
        fields.AddRange(
            nested.Select(field =>
                field with
                {
                    Setter = (record, value) =>
                    {
                        var next = field.Setter(record, value);
                        return owner.Get(record) is null && ContentEquality.AreEqual(owner.Get(next), blank)
                            ? record
                            : next;
                    },
                }
            )
        );
    }

    private static DefinitionFieldSpec List(in Member member, Type rowType, string help, ContentVocabulary vocabulary)
    {
        var (_, form, path, label, category, _, get, set) = member;
        if (rowType == typeof(Effect))
        {
            return RuleLists.EffectField<object>(
                path,
                label,
                category,
                help,
                record => (ImmutableArray<Effect>)get(record)!,
                (record, rows) => set(record, rows),
                vocabulary
            );
        }

        if (rowType == typeof(Condition))
        {
            return RuleLists.ConditionField<object>(
                path,
                label,
                category,
                help,
                record => (ImmutableArray<Condition>)get(record)!,
                (record, rows) => set(record, rows),
                vocabulary
            );
        }

        if (rowType == typeof(string))
        {
            return Field(member, DefinitionFieldKind.Text, typeof(string), help) with
            {
                Getter = record => string.Join(", ", (ImmutableArray<string>)get(record)!),
                Setter = (record, value) =>
                    set(
                        record,
                        ImmutableArray.Create(
                            (value as string ?? string.Empty).Split(
                                ',',
                                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                            )
                        )
                    ),
            };
        }

        // Rows that are one value each, such as a list of spells, have one column.
        DefinitionListColumn[] columns;
        if (rowType.IsEnum || ReferenceTarget(rowType) is not null)
        {
            var each = form?.Each ?? DefinitionFormSchema.Humanize(label);
            var target = ReferenceTarget(rowType);
            columns =
            [
                new DefinitionListColumn
                {
                    Name = each,
                    DisplayName = each,
                    ValueType = rowType,
                    Kind = rowType.IsEnum ? DefinitionFieldKind.Enum : DefinitionFieldKind.Reference,
                    ReferenceKind = target?.Kind ?? DefinitionReferenceKind.None,
                    ReferenceType = target?.Type,
                    Assets = form?.Asset ?? default,
                    Optional = false,
                    Getter = static row => row,
                    Setter = static (_, value) => value!,
                },
            ];
        }
        else if (rowType == typeof(LookLayer))
        {
            columns = LookFormFields.LayerColumns();
        }
        else if (rowType == typeof(LookDefinition))
        {
            columns = LookFormFields.LookColumns();
        }
        else
        {
            columns = Columns(rowType, vocabulary);
        }

        return Field(
            member,
            DefinitionFieldKind.List,
            typeof(ImmutableArray<>).MakeGenericType(rowType),
            help.Length > 0 ? help : $"{label} rows."
        ) with
        {
            ListRowType = rowType,
            ListColumns = columns,
            Getter = record => get(record) ?? RecordAccess.CreateImmutableArray(rowType, []),
            Setter = (record, value) =>
                set(
                    record,
                    RecordAccess.CreateImmutableArray(rowType, [.. ((IEnumerable?)value)?.Cast<object>() ?? []])
                ),
        };
    }

    private static DefinitionListColumn? Column(
        PropertyInfo property,
        FormAttribute? form,
        object? blank,
        ContentVocabulary vocabulary
    )
    {
        var declared = property.PropertyType;
        var effective = Nullable.GetUnderlyingType(declared) ?? declared;
        var nullable = IsNullable(property);
        var unset = blank is null ? null : property.GetValue(blank);
        var column = new DefinitionListColumn
        {
            Name = property.Name,
            DisplayName = Label(property, form, owner: null),
            ValueType = declared,
            Optional = nullable,
            Minimum = form is null || form.Min == long.MinValue ? null : (int)form.Min,
            Maximum = form is null || form.Max == long.MaxValue ? null : (int)form.Max,
            Unit = form?.Unit ?? FormUnit.None,
        };

        if (effective == typeof(LocalizationKey))
        {
            return column with { Kind = DefinitionFieldKind.LocalizationText };
        }

        if (effective == typeof(string))
        {
            return column with { Kind = DefinitionFieldKind.Text, Optional = true };
        }

        if (effective == typeof(LookTint))
        {
            var start = (LookTint?)unset ?? LookTint.White;
            return column with
            {
                Kind = DefinitionFieldKind.Text,
                ValueType = typeof(string),
                ColorAlpha = DrawsAlpha(property),
                Optional = true,
                DefaultValue = LookFormFields.FormatTint(start),
                Getter = row => LookFormFields.FormatTint((LookTint?)property.GetValue(row)),
                Setter = (row, value) =>
                    RecordAccess.SetMember(
                        row,
                        property.Name,
                        LookFormFields.ParseTint(value as string) ?? (nullable ? null : start)
                    ),
            };
        }

        if (effective == typeof(int) || effective == typeof(long) || effective == typeof(bool))
        {
            return column with
            {
                Kind =
                    effective == typeof(int) ? DefinitionFieldKind.Integer
                    : effective == typeof(long) ? DefinitionFieldKind.LongInteger
                    : DefinitionFieldKind.Boolean,
                DefaultValue = form?.Start ?? unset,
            };
        }

        if (effective.IsEnum)
        {
            return column with
            {
                Kind = nullable ? DefinitionFieldKind.Choice : DefinitionFieldKind.Enum,
                DefaultValue = unset,
            };
        }

        if (ReferenceTarget(effective) is { } target)
        {
            return column with
            {
                Kind = DefinitionFieldKind.Reference,
                ReferenceKind = target.Kind,
                ReferenceType = target.Type,
                Assets = form?.Asset ?? default,
            };
        }

        if (
            declared.IsGenericType
            && declared.GetGenericTypeDefinition() == typeof(ImmutableArray<>)
            && declared.GetGenericArguments()[0] == typeof(LootChoice)
        )
        {
            return column with
            {
                Kind = DefinitionFieldKind.List,
                ListRowType = typeof(LootChoice),
                NestedColumns = Columns(typeof(LootChoice), vocabulary),
                Getter = row => property.GetValue(row),
                Setter = (row, value) => RecordAccess.SetMember(row, property.Name, value),
            };
        }

        return declared == typeof(ImmutableArray<Condition>)
            ? RuleLists.Conditions<object>(
                column.Name,
                column.DisplayName,
                row => (ImmutableArray<Condition>)property.GetValue(row)!,
                (row, value) => RecordAccess.SetMember(row, property.Name, value),
                vocabulary
            )
            : null;
    }

    private static (DefinitionReferenceKind Kind, Type? Type)? ReferenceTarget(Type type)
    {
        if (type == typeof(AssetId))
        {
            return (DefinitionReferenceKind.Asset, null);
        }

        if (type == typeof(MapId))
        {
            return (DefinitionReferenceKind.Map, null);
        }

        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ContentId<>))
        {
            return null;
        }

        var target = type.GetGenericArguments()[0];
        var kind = Enum.TryParse(
            target.Name.Replace("Definition", string.Empty, StringComparison.Ordinal),
            out DefinitionReferenceKind found
        )
            ? found
            : DefinitionReferenceKind.Definition;
        return (kind, target);
    }

    private static string Prefix(Type definitionType)
    {
        var name = definitionType.Name;
        if (name.EndsWith("Definition", StringComparison.Ordinal))
        {
            name = name[..^"Definition".Length];
        }

        return DefinitionFormSchema.Humanize(name).Replace(' ', '-');
    }
}
