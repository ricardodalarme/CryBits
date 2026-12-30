using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>Where each built-in effect and condition sits in the add menu; a module's own go last.</summary>
internal static class RuleGroups
{
    private static readonly (string Group, string[] Types)[] Groups =
    [
        ("Vitals", ["Damage", "Heal", "ChangeVital", "Drain", "FullRestore", "Revive"]),
        (
            "Inventory and progress",
            ["GiveItem", "TakeItem", "GiveExperience", "GiveStatPoints", "ResetStats", "ChangeClass"]
        ),
        ("Movement", ["Warp", "SetRespawn", "Dash"]),
        ("Status and learning", ["ApplyStatus", "RemoveStatus", "LearnSpell", "LearnRecipe"]),
        ("World", ["SetVariable", "PlayVisual", "Summon", "QuestState", "Variable", "Map", "Chance", "Formula"]),
        ("Character", ["Level", "Class", "Stat", "VitalPercent", "HasStatus", "PartySize"]),
        ("Inventory", ["HasItem", "ItemEquipped", "FreeBagSlots"]),
        ("Combine", ["All", "Any", "None"]),
    ];

    public static string Of(Type type)
    {
        var name = type
            .Name.Replace("Effect", string.Empty, StringComparison.Ordinal)
            .Replace("Condition", string.Empty, StringComparison.Ordinal);
        var found = Array.FindIndex(Groups, group => group.Types.Contains(name));
        return found < 0 ? "Other" : Groups[found].Group;
    }

    public static string OfStep(CutsceneStepKind kind) =>
        kind switch
        {
            CutsceneStepKind.Camera or CutsceneStepKind.Zoom or CutsceneStepKind.Shake => "Camera",
            CutsceneStepKind.Fade or CutsceneStepKind.Bars or CutsceneStepKind.Title => "Screen",
            CutsceneStepKind.Appear
            or CutsceneStepKind.Leave
            or CutsceneStepKind.Walk
            or CutsceneStepKind.Turn
            or CutsceneStepKind.Animate => "Actors",
            _ => "Other",
        };
}
