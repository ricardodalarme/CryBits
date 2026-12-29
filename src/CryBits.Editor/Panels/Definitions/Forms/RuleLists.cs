using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// The condition and effect lists every editor form shares. A column shows only for the kinds that use it,
/// and the fields of each kind come from its record.
/// </summary>
internal static class RuleLists
{
    /// <summary>A column holding a list of conditions.</summary>
    internal static DefinitionListColumn Conditions(
        string name,
        string displayName,
        ContentVocabulary? vocabulary = null
    ) =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Kind = DefinitionFieldKind.List,
            ValueType = typeof(ImmutableArray<ConditionRow>),
            ListRowType = typeof(ConditionRow),
            NestedColumns = BuildConditionColumns(vocabulary ?? ContentVocabulary.BuiltIn),
        };

    /// <summary>A condition column of list rows that hold real conditions rather than editor rows.</summary>
    internal static DefinitionListColumn Conditions<TRow>(
        string name,
        string displayName,
        Func<TRow, ImmutableArray<Condition>> get,
        Func<TRow, ImmutableArray<Condition>, TRow> set,
        ContentVocabulary? vocabulary = null
    )
        where TRow : class =>
        Conditions(name, displayName, vocabulary) with
        {
            Getter = row => ConditionRow.From(get((TRow)row), vocabulary),
            Setter = (row, value) => set((TRow)row, ConditionRow.Build(Rows<ConditionRow>(value))),
        };

    /// <summary>A column holding a list of effects.</summary>
    internal static DefinitionListColumn Effects(
        string name,
        string displayName,
        ContentVocabulary? vocabulary = null
    ) =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Kind = DefinitionFieldKind.List,
            ValueType = typeof(ImmutableArray<EffectRow>),
            ListRowType = typeof(EffectRow),
            NestedColumns = BuildEffectColumns(vocabulary ?? ContentVocabulary.BuiltIn),
        };

    /// <summary>The generated form field that edits a definition's conditions.</summary>
    internal static DefinitionFieldSpec ConditionField<T>(
        string name,
        string displayName,
        string category,
        string description,
        Func<T, ImmutableArray<Condition>> get,
        Func<T, ImmutableArray<Condition>, T> set,
        ContentVocabulary? vocabulary = null
    )
        where T : class =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Category = category,
            Description = description,
            ValueType = typeof(ImmutableArray<ConditionRow>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(ConditionRow),
            ListColumns = BuildConditionColumns(vocabulary ?? ContentVocabulary.BuiltIn),
            Getter = record => ConditionRow.From(get((T)record), vocabulary),
            Setter = (record, value) => set((T)record, ConditionRow.Build(Rows<ConditionRow>(value))),
        };

    /// <summary>The generated form field that edits a definition's effects.</summary>
    internal static DefinitionFieldSpec EffectField<T>(
        string name,
        string displayName,
        string category,
        string description,
        Func<T, ImmutableArray<Effect>> get,
        Func<T, ImmutableArray<Effect>, T> set,
        ContentVocabulary? vocabulary = null
    )
        where T : class =>
        new()
        {
            Name = name,
            DisplayName = displayName,
            Category = category,
            Description = description,
            ValueType = typeof(ImmutableArray<EffectRow>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(EffectRow),
            ListColumns = BuildEffectColumns(vocabulary ?? ContentVocabulary.BuiltIn),
            Getter = record => EffectRow.From(get((T)record), vocabulary),
            Setter = (record, value) => set((T)record, EffectRow.Build(Rows<EffectRow>(value))),
        };

    private static IEnumerable<TRow> Rows<TRow>(object? value) =>
        value is System.Collections.IEnumerable rows ? rows.OfType<TRow>() : [];

    private static List<DefinitionListColumn> BuildConditionColumns(ContentVocabulary vocabulary) =>
        BuildRuleColumns<Condition>(
            vocabulary,
            "Check",
            typeof(LevelCondition),
            nestedConditions: null,
            includeConditions: false
        );

    private static List<DefinitionListColumn> BuildEffectColumns(ContentVocabulary vocabulary) =>
        BuildRuleColumns<Effect>(
            vocabulary,
            "Effect",
            typeof(ChangeVitalEffect),
            BuildConditionColumns(vocabulary),
            includeConditions: true
        );

    private static List<DefinitionListColumn> BuildRuleColumns<T>(
        ContentVocabulary vocabulary,
        string kindLabel,
        Type defaultKind,
        IReadOnlyList<DefinitionListColumn>? nestedConditions,
        bool includeConditions
    )
    {
        var kinds = new List<RuleKindChoice>(
            vocabulary.Of<T>().Select(static entry => new RuleKindChoice(entry.Name, entry.Type))
        );
        if (kinds.Count == 0)
        {
            kinds.Add(RuleKindChoice.Unknown);
        }

        var options = kinds.Cast<object>().ToList();
        if (!options.Contains(RuleKindChoice.Unknown))
        {
            options.Add(RuleKindChoice.Unknown);
        }

        var defaultChoice = kinds.FirstOrDefault(choice => choice.Type == defaultKind) ?? kinds[0];
        var types = kinds.Where(static kind => kind.Type is not null).Select(static kind => kind.Type!).ToArray();
        var fields = RuleFields.DescribeMany(types);
        var columns = new List<DefinitionListColumn>
        {
            new()
            {
                Name = "Kind",
                DisplayName = kindLabel,
                Kind = DefinitionFieldKind.Enum,
                ValueType = typeof(RuleKindChoice),
                Options = options,
                DefaultValue = defaultChoice,
                Getter = row => row is RuleRow rule ? rule.Kind : RuleKindChoice.Unknown,
                Setter = (row, value) =>
                    row is RuleRow rule ? rule.WithKind(value as RuleKindChoice ?? RuleKindChoice.Unknown) : row,
            },
        };

        foreach (var field in Order(fields))
        {
            if (field.IsConditions)
            {
                if (!includeConditions || nestedConditions is null)
                {
                    continue;
                }

                var conditions = Conditions("Conditions", "Only when", vocabulary) with
                {
                    Getter = row =>
                        row is RuleRow rule && rule.Get(field.Path) is { } value
                            ? value
                            : ImmutableArray<ConditionRow>.Empty,
                    Setter = (row, value) =>
                        row is RuleRow rule
                            ? rule.WithValue(field.Path, value ?? ImmutableArray<ConditionRow>.Empty)
                            : row,
                    VisibleFor = Visible(field),
                };
                columns.Add(conditions);
                continue;
            }

            columns.Add(BuildRuleColumn(field));
        }

        columns.Add(Carried("Original", typeof(T)));
        return columns;
    }

    private static IEnumerable<RuleField> Order(IEnumerable<RuleField> fields)
    {
        string[] preferred =
        [
            "Vital",
            "Item",
            "ClassId",
            "DamageType",
            "Visual",
            "Map",
            "Position.X",
            "Position.Y",
            "Status",
            "Category",
            "Spell",
            "Recipe",
            "Key",
            "Scope",
            "Operation",
            "Value",
            "MaxValue",
            "Amount",
            "Tiles",
            "HpPercent",
            "HealPercent",
            "DurationTicks",
            "Conditions",
            "Target",
            "AreaRadiusTiles",
            "ChancePercent",
            "AmountFormula",
            "DelayTicks",
            "RepeatCount",
            "RepeatIntervalTicks",
            "Level",
            "ClassId",
            "Operator",
            "Stats",
            "Percent",
            "Slots",
            "Quest",
            "State",
            "Map",
            "StatKey",
            "Expression",
            "Status",
            "MinStacks",
            "Size",
            "OtherKey",
            "OtherScope",
        ];
        return fields
            .OrderBy(field => Array.IndexOf(preferred, field.Path) is var at && at < 0 ? preferred.Length : at)
            .ThenBy(static field => field.Path, StringComparer.Ordinal);
    }

    private static Func<object?, bool> Visible(RuleField field) =>
        kind => kind is RuleKindChoice { Type: { } type } && field.Owners.Contains(type);

    private static DefinitionListColumn BuildRuleColumn(RuleField field)
    {
        var declared = field.ValueType;
        var effective = Nullable.GetUnderlyingType(declared) ?? declared;
        var nullable = Nullable.GetUnderlyingType(declared) is not null;
        var column = new DefinitionListColumn
        {
            Name = field.Path,
            DisplayName = field.Label,
            VisibleFor = Visible(field),
            Getter = row => row is RuleRow rule ? rule.Get(field.Path) : null,
            Setter = (row, value) => row is RuleRow rule ? rule.WithValue(field.Path, value) : row,
        };
        if (effective == typeof(LocalizationKey))
        {
            return column with { Kind = DefinitionFieldKind.LocalizationText, ValueType = typeof(LocalizationKey) };
        }

        if (effective == typeof(string))
        {
            return column with { Kind = DefinitionFieldKind.Text, ValueType = typeof(string), Optional = true };
        }

        if (effective == typeof(bool))
        {
            return column with { Kind = DefinitionFieldKind.Boolean, ValueType = typeof(bool) };
        }

        if (effective == typeof(int) || effective == typeof(long))
        {
            return column with
            {
                Kind = effective == typeof(int) ? DefinitionFieldKind.Integer : DefinitionFieldKind.LongInteger,
                ValueType = effective,
                Minimum = field.Form is { Min: > int.MinValue } form
                    ? (int)Math.Clamp(form.Min, int.MinValue, int.MaxValue)
                    : null,
                Maximum = field.Form is { Max: < int.MaxValue } max
                    ? (int)Math.Clamp(max.Max, int.MinValue, int.MaxValue)
                    : null,
                DefaultValue = DefaultNumber(field, effective),
            };
        }

        if (effective.IsEnum)
        {
            return column with
            {
                Kind = nullable ? DefinitionFieldKind.Choice : DefinitionFieldKind.Enum,
                ValueType = declared,
                DefaultValue = DefaultEnum(field, effective),
            };
        }

        if (ReferenceTarget(effective) is { } reference)
        {
            var nullableType = typeof(Nullable<>).MakeGenericType(effective);
            return column with
            {
                Kind = DefinitionFieldKind.Reference,
                ValueType = nullableType,
                ReferenceKind = reference.Kind,
                ReferenceType = reference.Type,
                Optional = true,
            };
        }

        return column with
        {
            Kind = DefinitionFieldKind.Text,
            ValueType = typeof(string),
            Optional = true,
        };
    }

    private static object DefaultNumber(RuleField field, Type type)
    {
        if (field.Form?.Start is { } start)
        {
            return type == typeof(long)
                ? Convert.ToInt64(start, CultureInfo.InvariantCulture)
                : Convert.ToInt32(start, CultureInfo.InvariantCulture);
        }

        long value = field.Path switch
        {
            "Amount" => 1,
            "Value" => 1,
            "ChancePercent" => 100,
            "Percent" => 100,
            "HealPercent" => 100,
            "HpPercent" => 100,
            "DurationTicks" => 1,
            "Tiles" => 1,
            "Slots" => 1,
            "MinStacks" => 1,
            "Level" => 1,
            "Size" => 2,
            _ => 0,
        };
        return type == typeof(long) ? value : (int)value;
    }

    private static object DefaultEnum(RuleField field, Type type)
    {
        if (field.Form?.Start is { } start && start.GetType() == type)
        {
            return start;
        }

        if (field.Path == "Operator")
        {
            return ComparisonOperator.GreaterOrEqual;
        }

        return Activator.CreateInstance(type)!;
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
        var kind = System.Enum.TryParse(
            target.Name.Replace("Definition", string.Empty, StringComparison.Ordinal),
            out DefinitionReferenceKind found
        )
            ? found
            : DefinitionReferenceKind.Definition;
        return (kind, target);
    }

    /// <summary>The generated form field that edits the steps of a cutscene.</summary>
    internal static DefinitionFieldSpec CutsceneSteps() =>
        new()
        {
            Name = "Steps",
            DisplayName = "Steps",
            Category = "Time line",
            Description = "What happens and when. Times are in ticks: 30 are one second.",
            ValueType = typeof(ImmutableArray<CutsceneStepRow>),
            Kind = DefinitionFieldKind.List,
            ListRowType = typeof(CutsceneStepRow),
            ListColumns = BuildStepColumns(),
            Getter = record => CutsceneStepRow.From(((CutsceneDefinition)record).Steps),
            Setter = (record, value) =>
                (CutsceneDefinition)record with
                {
                    Steps = CutsceneStepRow.Build(Rows<CutsceneStepRow>(value)),
                },
        };

    private static DefinitionListColumn[] BuildStepColumns()
    {
        static Func<object?, bool> When(params CutsceneStepKind[] kinds) =>
            kind => kind is CutsceneStepKind k && kinds.Contains(k);

        static DefinitionListColumn Words(string name, string display, CutsceneStepKind kind) =>
            Text(name, display, When(kind)) with
            {
                Kind = DefinitionFieldKind.LocalizationText,
                ValueType = typeof(LocalizationKey),
            };

        static DefinitionListColumn File(string name, string display, AssetKind asset, CutsceneStepKind kind) =>
            Reference(name, display, DefinitionReferenceKind.Asset, typeof(AssetId?), When(kind)) with
            {
                AssetKind = asset,
            };

        var tiled = When(CutsceneStepKind.Camera, CutsceneStepKind.Appear, CutsceneStepKind.Walk);
        return
        [
            Enum<CutsceneStepKind>("Kind", "Step", null),
            // Before the texts: taking up the authored step brings its text keys.
            Carried("Original", typeof(CutsceneStep)),
            Number("At", "Starts at (30 = 1 s)", typeof(int), static _ => true) with
            {
                Minimum = 0,
                Maximum = CutsceneDefinition.MaxTicks,
            },
            Number("Duration", "Lasts", typeof(int), static _ => true) with
            {
                Minimum = 0,
                Maximum = CutsceneDefinition.MaxTicks,
                DefaultValue = 30,
            },
            Enum<CameraFocus>("Focus", "Look at", When(CutsceneStepKind.Camera)),
            Text(
                "Actor",
                "Actor name",
                When(
                    CutsceneStepKind.Camera,
                    CutsceneStepKind.Appear,
                    CutsceneStepKind.Walk,
                    CutsceneStepKind.Turn,
                    CutsceneStepKind.Animate,
                    CutsceneStepKind.Emote,
                    CutsceneStepKind.Leave
                )
            ),
            Reference(
                "Npc",
                "NPC kind",
                DefinitionReferenceKind.Npc,
                typeof(ContentId<NpcDefinition>?),
                When(CutsceneStepKind.Camera, CutsceneStepKind.Appear)
            ),
            Number("TileX", "Tile X", typeof(int), tiled),
            Number("TileY", "Tile Y", typeof(int), tiled),
            Enum<Direction>("Facing", "Faces", When(CutsceneStepKind.Appear, CutsceneStepKind.Turn)) with
            {
                DefaultValue = Direction.Down,
            },
            Flag("Replaces", "Hide the real ones", When(CutsceneStepKind.Appear)) with
            {
                DefaultValue = true,
            },
            Enum<ActorAnimation>("Animation", "Does", When(CutsceneStepKind.Animate)),
            Text("Emote", "Animation name", When(CutsceneStepKind.Emote)),
            Flag("Out", "To black", When(CutsceneStepKind.Fade)),
            Flag("Hide", "Bars leave", When(CutsceneStepKind.Bars)),
            Number("Percent", "Size %", typeof(int), When(CutsceneStepKind.Zoom, CutsceneStepKind.Picture)) with
            {
                DefaultValue = 100,
            },
            Number("Pixels", "Shake (pixels)", typeof(int), When(CutsceneStepKind.Shake)) with
            {
                DefaultValue = 3,
            },
            Words("Heading", "Title", CutsceneStepKind.Title),
            Words("Subtitle", "Subtitle", CutsceneStepKind.Title),
            Words("Speaker", "Who speaks", CutsceneStepKind.Dialogue),
            Words("Line", "Says ({name} is the watcher)", CutsceneStepKind.Dialogue),
            File("Picture", "Picture", AssetKind.Texture, CutsceneStepKind.Picture),
            Number("X", "Across (0-1000)", typeof(int), When(CutsceneStepKind.Picture)) with
            {
                DefaultValue = 500,
            },
            Number("Y", "Down (0-1000)", typeof(int), When(CutsceneStepKind.Picture)) with
            {
                DefaultValue = 500,
            },
            Flag("Moves", "Moves", When(CutsceneStepKind.Picture)),
            Number("ToX", "To across", typeof(int), When(CutsceneStepKind.Picture)) with
            {
                DefaultValue = 500,
            },
            Number("ToY", "To down", typeof(int), When(CutsceneStepKind.Picture)) with
            {
                DefaultValue = 500,
            },
            Number("Fade", "Fades for", typeof(int), When(CutsceneStepKind.Picture)) with
            {
                Minimum = 0,
            },
            File("Music", "Music", AssetKind.Music, CutsceneStepKind.Music),
            File("Sound", "Sound", AssetKind.Sound, CutsceneStepKind.Sound),
        ];
    }

    private static DefinitionListColumn Enum<T>(string name, string display, Func<object?, bool>? visible) =>
        new()
        {
            Name = name,
            DisplayName = display,
            Kind = DefinitionFieldKind.Enum,
            ValueType = typeof(T),
            Optional = false,
            VisibleFor = visible,
        };

    private static DefinitionListColumn Reference(
        string name,
        string display,
        DefinitionReferenceKind kind,
        Type type,
        Func<object?, bool> visible
    ) =>
        new()
        {
            Name = name,
            DisplayName = display,
            Kind = DefinitionFieldKind.Reference,
            ReferenceKind = kind,
            ValueType = type,
            VisibleFor = visible,
        };

    private static DefinitionListColumn Text(string name, string display, Func<object?, bool> visible) =>
        new()
        {
            Name = name,
            DisplayName = display,
            VisibleFor = visible,
        };

    private static DefinitionListColumn Number(string name, string display, Type type, Func<object?, bool> visible) =>
        new()
        {
            Name = name,
            DisplayName = display,
            ValueType = type,
            Kind = type == typeof(long) ? DefinitionFieldKind.LongInteger : DefinitionFieldKind.Integer,
            VisibleFor = visible,
        };

    private static DefinitionListColumn Flag(string name, string display, Func<object?, bool> visible) =>
        new()
        {
            Name = name,
            DisplayName = display,
            Kind = DefinitionFieldKind.Boolean,
            ValueType = typeof(bool),
            VisibleFor = visible,
        };

    // Never shown: the authored value travels with its row when rows move or are removed.
    private static DefinitionListColumn Carried(string name, Type type) =>
        new()
        {
            Name = name,
            DisplayName = name,
            Kind = DefinitionFieldKind.Carried,
            ValueType = type,
            VisibleFor = static _ => false,
        };
}
