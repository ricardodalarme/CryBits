using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;

namespace CryBits.Content.Validation;

/// <summary>
/// Localization rules: every referenced key resolves in the fallback locale and no translation is
/// empty.
/// </summary>
/// <remarks>
/// <para>
/// The fallback locale is the completeness baseline: a key that exists only in another locale cannot
/// be resolved from every client, so it counts as missing. Missing keys are reported once per key,
/// after a deterministic sweep of definitions and maps, because the fix is one catalog entry.
/// </para>
/// <para>
/// An empty or whitespace translation is a warning, not an error: the key exists and the content can
/// still be validated, but the rendered text is blank. Whether a warning blocks publishing is the
/// W2-H publish policy's decision; this validator only records the defect and never decides
/// publishability from a warning.
/// </para>
/// </remarks>
internal static class LocalizationRules
{
    /// <summary>Runs the localization rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        ValidateTranslations(context);

        foreach (var key in CollectReferencedKeys(context))
        {
            if (!context.Localization.HasKey(key))
            {
                context.Error(
                    ValidationCodes.MissingKey,
                    FormattableString.Invariant(
                        $"The fallback locale '{context.Localization.FallbackLocale}' does not define the key '{key.Value}'."),
                    key.Value);
            }
        }
    }

    private static void ValidateTranslations(ValidationContext context)
    {
        foreach (var locale in context.Localization.SortedLocales)
        {
            var catalog = context.Localization.Locales[locale];
            foreach (var entry in catalog.EntriesSortedByKey)
            {
                if (!string.IsNullOrWhiteSpace(entry.Value))
                {
                    continue;
                }

                context.Warning(
                    ValidationCodes.EmptyTranslation,
                    FormattableString.Invariant(
                        $"The locale '{locale}' defines the key '{entry.Key.Value}' with empty text."),
                    entry.Key.Value);
            }
        }
    }

    private static List<LocalizationKey> CollectReferencedKeys(ValidationContext context)
    {
        var keys = new List<LocalizationKey>();
        var seen = new HashSet<LocalizationKey>();

        void Add(LocalizationKey key)
        {
            if (!key.IsEmpty && seen.Add(key))
            {
                keys.Add(key);
            }
        }

        foreach (var definition in context.Definitions.Classes.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
            foreach (var look in definition.Looks)
            {
                Add(look.Name);
                AddOptional(look.Description, Add);
            }
        }

        foreach (var definition in context.Definitions.Items.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
            AddOptional(definition.Dialogue, Add);
            AddOptional(definition.Title, Add);
            foreach (var rule in definition.Rules)
            {
                if (!rule.Text.IsEmpty)
                {
                    Add(rule.Text);
                }
            }

        }

        foreach (var definition in context.Definitions.VisualEffects.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
        }

        foreach (var definition in context.Definitions.LootTables.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
        }

        foreach (var definition in context.Definitions.Shops.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
        }

        foreach (var definition in context.Definitions.Tilesets.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
        }

        foreach (var definition in context.Definitions.Get<QuestDefinition>().All)
        {
            foreach (var objective in definition.Objectives)
            {
                if (!objective.Label.IsEmpty)
                {
                    Add(objective.Label);
                }
            }
        }

        foreach (var definition in context.Definitions.Get<DialogueDefinition>().All)
        {
            foreach (var node in definition.Nodes)
            {
                Add(node.Text);
                foreach (var choice in node.Choices)
                {
                    Add(choice.Text);
                    if (!choice.LockedText.IsEmpty)
                    {
                        Add(choice.LockedText);
                    }
                }
            }
        }

        foreach (var definition in context.Definitions.Events.All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
            foreach (var page in definition.Pages)
            {
                if (!page.Help.IsEmpty)
                {
                    Add(page.Help);
                }

                AddCommands(page.Commands, Add);
            }
        }

        foreach (var definition in context.Definitions.Get<QuestDefinition>().All)
        {
            Add(definition.Name);
            AddOptional(definition.Description, Add);
        }

        foreach (var map in context.Maps.All)
        {
            Add(map.Definition.Name);
        }

        return keys;
    }

    private static void AddCommands(ImmutableArray<EventCommand> commands, Action<LocalizationKey> add)
    {
        foreach (var command in commands)
        {
            switch (command)
            {
                case NoticeCommand notice:
                    add(notice.Text);
                    break;
                case RepeatCommand loop:
                    AddCommands(loop.Commands, add);
                    break;
                case SayCommand say:
                    add(say.Text);
                    break;
                case ChoicesCommand question:
                    add(question.Text);
                    foreach (var choice in question.Choices)
                    {
                        add(choice.Text);
                        AddCommands(choice.Commands, add);
                    }

                    break;
                case IfCommand branch:
                    AddCommands(branch.Then, add);
                    AddCommands(branch.Else, add);
                    break;
            }
        }
    }

    private static void AddOptional(LocalizationKey? key, Action<LocalizationKey> add)
    {
        if (key is { } value)
        {
            add(value);
        }
    }
}
