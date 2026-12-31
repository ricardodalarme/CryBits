using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Editor.Panels.Definitions.Forms;

internal static partial class RuleLists
{
    /// <summary>The generated form field that edits the steps of a cutscene.</summary>
    internal static DefinitionFieldSpec CutsceneSteps() =>
        new()
        {
            Name = "Steps",
            DisplayName = "Steps",
            Category = "Time line",
            Description = "What happens and when.",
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
            Number("At", "Starts at", typeof(int), static _ => true) with
            {
                Unit = FormUnit.Ticks,
                Minimum = 0,
                Maximum = CutsceneDefinition.MaxTicks,
            },
            Number("Duration", "Lasts", typeof(int), static _ => true) with
            {
                Unit = FormUnit.Ticks,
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
            Flag("Out", "To black", When(CutsceneStepKind.Fade)),
            Flag("Hide", "Bars leave", When(CutsceneStepKind.Bars)),
            Number("Percent", "Size %", typeof(int), When(CutsceneStepKind.Zoom, CutsceneStepKind.Picture)) with
            {
                DefaultValue = 100,
            },
            Number("Pixels", "Shake", typeof(int), When(CutsceneStepKind.Shake)) with
            {
                Unit = FormUnit.Pixels,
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
                Unit = FormUnit.Ticks,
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
}
