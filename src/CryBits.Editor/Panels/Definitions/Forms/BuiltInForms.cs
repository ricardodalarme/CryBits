using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>The few rows of the built-in forms that their records cannot describe.</summary>
internal static class BuiltInForms
{
    internal static void Register(DefinitionFormRegistry registry, ContentVocabulary? vocabulary = null)
    {
        var rules = vocabulary ?? ContentVocabulary.BuiltIn;
        Change<ClassDefinition>(registry, rules, fields =>
        {
            Replace(
                fields,
                "AllowedGenders",
                Allows("AllowsMale", "Male", Gender.Male),
                Allows("AllowsFemale", "Female", Gender.Female)
            );
            Replace(fields, "LevelRewards", ClassFormFields.LevelRewards(rules));
            Replace(fields, "ExperienceTable", ClassFormFields.ExperienceTable());
        });

        // An item's bonus is a flat amount; the other members of the row are for classes.
        Change<ItemDefinition>(registry, rules, fields =>
        {
            AimShots(fields);
            var at = IndexOf(fields, "Modifiers");
            fields[at] = fields[at] with
            {
                ListColumns =
                [
                    .. fields[at]
                        .ListColumns.Where(static column => column.Name is "Kind" or "Amount")
                        .Select(static column =>
                            column.Name == "Amount" ? column with { DisplayName = "Bonus" } : column
                        ),
                ],
            };
        });

        // The steps are of many kinds, so they are edited as rows that show the fields of their own.
        Change<CutsceneDefinition>(registry, rules, fields => fields.Add(RuleLists.CutsceneSteps()));

        Change<NpcDefinition>(registry, rules, fields =>
        {
            AimShots(fields);
            var rules = IndexOf(fields, "Rules");
            fields[rules] = fields[rules] with
            {
                ListColumns =
                [
                    .. fields[rules]
                        .ListColumns.Select(static column =>
                            column.Name == "Value"
                                ? column with
                                {
                                    VisibleFor = static kind =>
                                        kind
                                            is BehaviorWhen.HealthBelow
                                                or BehaviorWhen.TargetWithin
                                                or BehaviorWhen.TargetBeyond
                                                or BehaviorWhen.AllyHurt
                                                or BehaviorWhen.Chance,
                                }
                                : column
                        ),
                ],
            };
            fields.Insert(
                rules,
                new DefinitionFieldSpec
                {
                    Name = "StartFrom",
                    DisplayName = "Start from",
                    Category = "Rules",
                    Description = "Replaces the rules with a ready list you can then change.",
                    ValueType = typeof(BehaviorPreset),
                    Kind = DefinitionFieldKind.Enum,
                    Getter = static _ => BehaviorPreset.Keep,
                    Setter = static (record, value) =>
                        (BehaviorPreset)value! == BehaviorPreset.Keep
                            ? record
                            : (NpcDefinition)record with
                            {
                                Rules = BehaviorRules.Preset((BehaviorPreset)value),
                            },
                }
            );
        });
    }

    // Only a shot has a speed, and a shot needs one.
    private static void AimShots(List<DefinitionFieldSpec> fields)
    {
        var at = IndexOf(fields, "Weapon.Shape");
        var shape = fields[at].Setter;
        var speed = fields[IndexOf(fields, "Weapon.ProjectileSpeed")];
        fields[at] = fields[at] with
        {
            Setter = (record, value) =>
            {
                var next = shape(record, value);
                var current = speed.Getter(next) is int set ? set : 0;
                var wanted =
                    value is not WeaponShape.Projectile ? 0
                    : current > 0 ? current
                    : 384;
                return current == wanted ? next : speed.Setter(next, wanted);
            },
        };
    }

    private static DefinitionFieldSpec Allows(string name, string label, Gender gender) =>
        new()
        {
            Name = name,
            DisplayName = label,
            Category = "General",
            Description = $"Whether a player may choose the class as {label.ToLowerInvariant()}.",
            ValueType = typeof(bool),
            Kind = DefinitionFieldKind.Boolean,
            Getter = record => ((ClassDefinition)record).AllowedGenders.HasFlag(gender),
            Setter = (record, value) =>
            {
                var hero = (ClassDefinition)record;
                return hero with
                {
                    AllowedGenders = value is true ? hero.AllowedGenders | gender : hero.AllowedGenders & ~gender,
                };
            },
        };

    private static void Change<T>(
        DefinitionFormRegistry registry,
        ContentVocabulary vocabulary,
        Action<List<DefinitionFieldSpec>> change
    )
        where T : Definition<T>
    {
        var fields = DefinitionFormSchema.Auto(typeof(T), vocabulary).Fields.ToList();
        change(fields);
        registry.RegisterForm<T>(DefinitionFormSchema.Create(typeof(T), fields));
    }

    private static int IndexOf(List<DefinitionFieldSpec> fields, string name) =>
        fields.FindIndex(field => field.Name == name);

    private static void Replace(List<DefinitionFieldSpec> fields, string name, params DefinitionFieldSpec[] with)
    {
        var at = IndexOf(fields, name);
        fields.RemoveAt(at);
        fields.InsertRange(at, with);
    }
}
