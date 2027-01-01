using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Previews;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace CryBits.Editor.Tests;

/// <summary>Cutting a sheet into a walking character without writing rectangles.</summary>
public sealed class AnimationEditorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("crybits-animations-").FullName;
    private readonly FakeEditorDialogs _dialogs = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public Task An_imported_rpg_maker_sheet_walks_without_any_editing() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = Path.Combine(_root, "game");
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(game, ct);
            var shell = editor.Workspace!;

            await shell.Assets.ImportAssetAsync(Picture("$hero.png", 96, 128), AssetUse.Character);
            await shell.Assets.ImportAssetAsync(Picture("xp.png", 128, 192), AssetUse.Character);

            Assert.Empty(_dialogs.Errors);
            var assets = EditorProjects
                .Open(game)
                .Snapshot.Assets.Items.Where(asset => asset.Kind == AssetKind.SpriteSheet)
                .ToArray();
            Assert.Equal(2, assets.Length);
            Assert.All(assets, asset => Assert.True(asset.SpriteSheet!.TryGetAnimation("walk", out _)));
            Assert.All(assets, asset => Assert.NotEqual(0, asset.PivotY));
        });

    [Fact]
    public Task Looking_changes_nothing_and_a_cut_can_be_undone_saved_and_read_again() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            var manifest = Path.Combine(game, "assets.json");
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            var written = File.ReadAllText(manifest);

            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.Cutter.Pattern = module.Cutter.Patterns.Single(pattern =>
                pattern.Kind == SheetPatternKind.RpgMakerSingle
            );
            module.ClipList.SelectedClip = "idle";
            module.Preview.Advance();
            module.Preview.StepCommand.Execute(null);

            Assert.False(shell.Checking.IsDirty);
            var before = module.Preview.Shown!;

            module.Cutter.CutCommand.Execute(null);

            Assert.True(shell.Checking.IsDirty);
            Assert.Contains("walk (4)", module.Preview.Summary, StringComparison.Ordinal);
            shell.UndoCommand.Execute(null);
            Assert.False(shell.Checking.IsDirty);
            Assert.Equal(before.Frames, module.Preview.Shown!.Frames);
            shell.RedoCommand.Execute(null);
            var cut = module.Preview.Shown!;

            await shell.Projects.SaveAsync(ct);

            Assert.Equal("Saved.", shell.StatusMessage);
            Assert.NotEqual(written, File.ReadAllText(manifest));
            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(cut.Id);
            Assert.Equal(cut.Frames, saved.Frames);
            Assert.Equal((cut.PivotX, cut.PivotY), (saved.PivotX, saved.PivotY));
            // The knight keeps its attack, which the cut does not make.
            Assert.Equal(
                before.SpriteSheet!.Animations.Select(clip => clip.Name).Order(),
                saved.SpriteSheet!.Animations.Select(clip => clip.Name).Order()
            );
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task A_maker_builds_an_animation_step_by_step_and_it_survives_a_reopen() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            var others = SheetPatterns.Read(module.Preview.Shown!).ToDictionary(clip => clip.Name);

            Assert.True(module.ClipList.AddClip("Sit"), module.Status);
            module.Timeline.AddStepCommand.Execute(null);
            // The knight faces down on the third row: its third picture moves every direction to column three.
            module.Timeline.PickPicture(33, 33);
            module.Timeline.Milliseconds = 500;
            module.Timeline.EarlierCommand.Execute(null);
            module.ClipList.Repeats = false;

            Assert.Equal("sit", module.ClipList.SelectedClip);
            Assert.Equal([500, 333], module.Timeline.Steps.Select(step => step.Milliseconds));
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Preview.Shown!.Id);
            var clips = SheetPatterns.Read(saved).ToDictionary(clip => clip.Name);
            var sit = clips["sit"];
            Assert.False(sit.Loop);
            Assert.All(sit.Directions, direction => Assert.Equal([32, 0], direction.Select(frame => frame.X)));
            Assert.All(sit.Directions, direction =>
                Assert.Equal([15, 10], direction.Select(frame => frame.DurationTicks))
            );
            // Nothing else about the sheet moved.
            foreach (var (name, before) in others)
            {
                Assert.Equal(before.Loop, clips[name].Loop);
                Assert.Equal(before.FrameTicks, clips[name].FrameTicks);
                Assert.Equal(
                    before.Directions.SelectMany(direction => direction),
                    clips[name].Directions.SelectMany(direction => direction)
                );
            }

            module.Timeline.DirectionCount = 8;
            Assert.Equal(8, module.Timeline.Facings.Count);
            module.Timeline.DirectionCount = 4;
            Assert.Equal(
                sit.Directions.SelectMany(direction => direction),
                SheetPatterns
                    .Read(module.Preview.Shown!)
                    .Single(clip => clip.Name == "sit")
                    .Directions.SelectMany(direction => direction)
            );

            Assert.True(module.ClipList.RenameClip("rest"), module.Status);
            Assert.Contains("rest", module.ClipList.Clips);
            module.ClipList.DeleteClipCommand.Execute(null);
            Assert.DoesNotContain("rest", module.ClipList.Clips);
            module.ClipList.SelectedClip = "idle";
            Assert.False(module.ClipList.DeleteClipCommand.CanExecute(null));
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task The_preview_wears_equipment_and_says_which_layers_do_not_match() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");

            Assert.Single(module.Wardrobe.Layers);
            module.Wardrobe.SelectedLook = module.Wardrobe.Looks.First(look =>
                look.Look?.Layers.Any(layer => layer.Sheet == module.Cutter.SelectedSheet.Id) == true
            );
            var dressed = module.Wardrobe.Layers.Count;
            module.Wardrobe.Wearables.First().IsWorn = true;

            Assert.True(module.Wardrobe.Layers.Count > dressed);
            Assert.False(shell.Checking.IsDirty);

            Assert.True(module.ClipList.AddClip("sit"), module.Status);

            Assert.Contains(module.Wardrobe.Report, line => line.Contains("has no sit", StringComparison.Ordinal));
            // What was worn stays worn after an edit.
            Assert.True(module.Wardrobe.Wearables.First().IsWorn);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task A_side_can_be_the_mirror_of_the_other_and_stays_so_after_a_reopen() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            Assert.False(module.Timeline.MirrorCommand.CanExecute(null));
            module.Timeline.SelectedFacing = module.Timeline.Facings.Single(facing => facing.Name == "Left");

            module.Timeline.MirrorCommand.Execute(null);

            Assert.All(module.Timeline.Steps, step => Assert.True(step.Mirrored));
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);
            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Preview.Shown!.Id);
            Assert.All(SheetPatterns.Read(saved), clip =>
                Assert.Equal(clip.Directions[1].Select(frame => frame with { Mirrored = true }), clip.Directions[3])
            );
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task A_sheet_with_gaps_is_cut_and_its_pictures_picked() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = Path.Combine(_root, "game");
            using var provider = Build(out var editor);
            await editor.NewProjectAsync(game, ct);
            var shell = editor.Workspace!;
            await shell.Assets.ImportAssetAsync(Picture("gaps.png", 54, 72), AssetUse.Character);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.Pattern = module.Cutter.Patterns.Single(pattern => pattern.Kind == SheetPatternKind.Walk3x4);
            module.Cutter.Edge = 1;
            module.Cutter.Gap = 2;

            module.Cutter.CutCommand.Execute(null);

            Assert.Contains("16×16", module.Preview.Summary, StringComparison.Ordinal);
            module.ClipList.SelectedClip = "idle";
            // A click in the gap does nothing; one on the second picture of the third row takes it.
            var before = module.Preview.Shown!.Frames;
            module.Timeline.PickPicture(18, 40);
            Assert.Equal(before, module.Preview.Shown.Frames);
            module.Timeline.PickPicture(20, 40);
            Assert.Contains(module.Preview.Shown.Frames, frame => (frame.X, frame.Y) == (19, 37));
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);
        });

    [Fact]
    public Task The_boxes_keep_showing_their_choice_after_the_sheet_changes() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            shell.SelectedModule = module;
            var window = new ShellWindow
            {
                DataContext = editor,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            // The spider has other animations than the knight, so the list is refilled.
            foreach (var sheet in new[] { "knight.png", "spider.png", "look-armor.png", "knight.png" })
            {
                module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(entry => entry.Name == sheet);
                AvaloniaTestHost.Pump();
                Assert.NotNull(Animations(window).SelectedItem);
                foreach (var name in new[] { "Facing", "Class look", "Directions" })
                {
                    Assert.True(Box(window, name).SelectedItem is not null, $"{name} is blank for {sheet}");
                }
            }

            Assert.True(module.ClipList.AddClip("sit"), module.Status);
            AvaloniaTestHost.Pump();
            Assert.Equal("sit", Animations(window).SelectedItem);
            window.Close();
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task Changing_the_speed_of_a_body_says_which_layers_now_drift() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.ClipList.SelectedClip = "attack";

            module.Timeline.Milliseconds = 500;

            Assert.Contains(module.Wardrobe.Report, line =>
                line.Contains("look-weapon-sword.png): attack runs at a different speed.", StringComparison.Ordinal)
            );
            Assert.Contains("own animations", module.Wardrobe.Report[0], StringComparison.Ordinal);
            Directory.Delete(game, recursive: true);
        });

    private static ListBox Animations(Window window) =>
        window
            .GetVisualDescendants()
            .OfType<ListBox>()
            .Single(list => AutomationProperties.GetName(list) == "Animation list");

    private static ComboBox Box(Window window, string name) =>
        window.GetVisualDescendants().OfType<ComboBox>().Single(box => AutomationProperties.GetName(box) == name);

    [Fact]
    public void A_layer_that_differs_is_reported_in_words()
    {
        var body = Sheet(SheetPatterns.Cut(96, 128, new SheetCutOptions(SheetPatternKind.Walk3x4)), 96, 128);
        var other = Sheet(SheetPatterns.Cut(128, 192, new SheetCutOptions(SheetPatternKind.RpgMakerXp)), 128, 192);

        Assert.Empty(LayerPreview.Mismatches(body, body));
        var problems = LayerPreview.Mismatches(body, other).ToArray();
        Assert.Contains(problems, problem => problem.Contains("32×48", StringComparison.Ordinal));
        Assert.Contains("walk has 4 step(s), this sheet has 2.", problems);
    }

    private static AssetDescriptor Sheet(IReadOnlyList<SheetClip> clips, int width, int height)
    {
        var cut = SheetPatterns.Build(clips);
        return new AssetDescriptor(
            new AssetId(Guid.NewGuid()),
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("sheet"),
            width,
            height,
            0,
            0,
            0,
            cut.Frames,
            cut.Sheet
        );
    }

    [Fact]
    public Task Marks_and_the_next_animation_are_set_saved_and_move_with_their_steps() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.ClipList.SelectedClip = "attack";
            module.ClipList.Repeats = false;
            var effect = module.Marks.Effects[1];
            var sound = module.Marks.Sounds[1];

            module.Marks.SelectedNext = "walk";
            module.Timeline.SelectedStep = 1;
            module.Marks.HitHere = true;
            module.Marks.SoundHere = true;
            module.Marks.SelectedSound = sound;
            module.Marks.SelectedEffect = effect;

            Assert.Equal("hit, sound, effect", module.Timeline.Steps[1].Marks);
            module.Timeline.EarlierCommand.Execute(null);
            Assert.Equal("hit, sound, effect", module.Timeline.Steps[0].Marks);
            Assert.True(module.Marks.HitHere);
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Preview.Shown!.Id);
            Assert.True(saved.SpriteSheet!.TryGetAnimation("attack", out var attack));
            Assert.Equal("walk", attack!.Next);
            Assert.Equal(
                [
                    new(0, AnimationMarkKind.Hit),
                    new(0, AnimationMarkKind.Sound, sound.Id),
                    new AnimationMark(0, AnimationMarkKind.Effect, effect.Id),
                ],
                attack.Marks.OrderBy(mark => mark.Kind)
            );

            module.ClipList.SelectedClip = "walk";
            Assert.True(module.ClipList.RenameClip("stroll"), module.Status);
            module.ClipList.SelectedClip = "attack";
            Assert.Equal("stroll", module.Marks.SelectedNext);
            module.ClipList.SelectedClip = "stroll";
            module.ClipList.DeleteClipCommand.Execute(null);
            module.ClipList.SelectedClip = "attack";
            Assert.Equal("Nothing", module.Marks.SelectedNext);
            DeleteWhenFree(game);
        });

    [Fact]
    public Task Hand_and_head_points_are_set_saved_and_stay_with_their_picture() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.ClipList.SelectedClip = "attack";
            module.Timeline.SelectedStep = 1;
            var picture = module.Anchors.StepPicture!.Value;
            Assert.False(module.Anchors.HasOwnAnchor);

            module.Anchors.PlacePoint(3, 5);
            Assert.Equal((3, 5), module.Anchors.StepAnchor);
            module.Timeline.Milliseconds = 500;
            Assert.Equal((3, 5), module.Anchors.StepAnchor);
            module.Anchors.SelectedPoint = "Head";
            module.Anchors.PlacePoint(7, 1);
            module.Anchors.CopyPointCommand.Execute(null);
            module.Timeline.SelectedStep = 0;
            Assert.Equal((7, 1), module.Anchors.StepAnchor);
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Preview.Shown!.Id).SpriteSheet!;
            Assert.Equal((3, 5), saved.AnchorOn(picture, AnchorPoint.Hand));
            Assert.Equal((7, 1), saved.AnchorOn(picture, AnchorPoint.Head));

            module.Timeline.SelectedStep = 1;
            module.Anchors.SelectedPoint = "Hand";
            module.Anchors.RemovePointCommand.Execute(null);
            Assert.False(module.Anchors.HasOwnAnchor);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task The_standalone_preview_advances_while_playing() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.ClipList.SelectedClip = "walk";
            module.Preview.IsPlaying = false;
            module.Preview.Advance();
            Assert.Equal(0, module.Preview.Tick);
            module.Preview.IsPlaying = true;
            for (var tick = 0; tick < 8; tick++)
            {
                module.Preview.Advance();
            }

            Assert.Equal(8, module.Preview.Tick);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task Many_pictures_become_a_character_sheet() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            string[] files =
            [
                Picture("hero_walk_down_2.png", 16, 16),
                Picture("hero_walk_down_10.png", 16, 16),
                Picture("hero_walk_up_1.png", 16, 16),
                Picture("hero_walk_right_1.png", 12, 14),
                Picture("hero_attackDown1.png", 24, 16),
                Picture("hero_wave_1.png", 16, 16),
            ];

            await module.ImportPictures!(files);

            Assert.Equal("hero.png", module.Cutter.SelectedSheet!.Name);
            Assert.Contains("walk left is right, mirrored.", module.Status, StringComparison.Ordinal);
            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Cutter.SelectedSheet.Id);
            var sheet = saved.SpriteSheet!;
            Assert.Equal(
                ["idle", "walk", "attack", "wave"],
                sheet
                    .Animations.Select(clip => clip.Name)
                    .OrderBy(name =>
                        name == "idle" ? 0
                        : name == "walk" ? 1
                        : name == "attack" ? 2
                        : 3
                    )
            );
            Assert.True(sheet.TryGetAnimation("walk", out var walk));
            Assert.Equal(2, walk!.FramesPerDirection(sheet.Directions));
            // Left is the right picture flipped.
            Assert.True(saved.Frames[walk.FrameIndices[6]].Mirrored);
            Assert.Equal(24, saved.Frames[0].Width);
            Assert.True(sheet.TryGetAnimation("attack", out var attack));
            Assert.False(attack!.Loop);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task The_screen_shows_the_sheet_and_every_direction() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var editor);
            await editor.OpenProjectAsync(game, ct);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            shell.SelectedModule = module;
            module.Cutter.SelectedSheet = module.Cutter.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.Wardrobe.SelectedLook = module.Wardrobe.Looks[1];
            module.Wardrobe.Wearables.First().IsWorn = true;
            module.ClipList.SelectedClip = "walk";
            module.Preview.IsPlaying = false;
            module.Preview.Advance();
            module.Preview.IsPlaying = true;
            module.Preview.Advance();

            var window = new ShellWindow
            {
                DataContext = editor,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();
            var preview = window.GetVisualDescendants().OfType<SheetPreviewControl>().Single();
            var ground = window.GetVisualDescendants().OfType<PreviewGroundControl>().Single();
            var names = window.GetVisualDescendants().OfType<Control>().Select(AutomationProperties.GetName).ToArray();
            Assert.Equal(module.Preview.Animation, preview.Animation);
            Assert.Equal(module.Preview.Tick, preview.Tick);
            Assert.Equal(EditorProjects.Open(game).Snapshot.Rules.TileSize * 2, module.Preview.GroundTileSize);
            Assert.Equal(module.Preview.GroundTileSize, ground.TileSize);
            Assert.DoesNotContain("On a map", names);
            Assert.DoesNotContain("Preview map", names);
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            var previewPath = Path.Combine(_root, "animation-preview.png");
            frame.Save(previewPath, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            using var rendered = SKBitmap.Decode(File.ReadAllBytes(previewPath));
            Assert.NotNull(rendered);
            var previewOrigin = preview.TranslatePoint(new Point(), window);
            Assert.NotNull(previewOrigin);
            var left = Math.Max(0, (int)Math.Floor(previewOrigin.Value.X));
            var top = Math.Max(0, (int)Math.Floor(previewOrigin.Value.Y));
            var right = Math.Min(rendered.Width, left + (int)Math.Ceiling(preview.Bounds.Width));
            var bottom = Math.Min(rendered.Height, top + (int)Math.Ceiling(preview.Bounds.Height));
            var inkLeft = right;
            var inkRight = left;
            for (var y = top; y < bottom; y++)
            {
                for (var x = left; x < right; x++)
                {
                    var colour = rendered.GetPixel(x, y);
                    if (colour.Red < 48 && colour.Green < 48 && colour.Blue < 48)
                    {
                        inkLeft = Math.Min(inkLeft, x);
                        inkRight = Math.Max(inkRight, x);
                    }
                }
            }

            Assert.InRange(inkRight - inkLeft + 1, 20, 40);
            if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
            {
                frame.Save(
                    Path.Combine(folder, "animations.png"),
                    new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
                );
            }

            window.Close();
            Directory.Delete(game, recursive: true);
        });

    private string Picture(string name, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private ServiceProvider Build(out EditorViewModel editor)
    {
        var services = new ServiceCollection();
        services.AddSingleton(
            new EditorShellOptions
            {
                ValidationDebounce = TimeSpan.Zero,
                RecentProjectsFile = Path.Combine(_root, "recent.txt"),
            }
        );
        services.AddSingleton<IEditorDialogs>(_dialogs);
        services.AddSingleton<EditorViewModel>();
        var provider = services.BuildServiceProvider();
        editor = provider.GetRequiredService<EditorViewModel>();
        return provider;
    }

    // Windows can still hold a copied interface file for a moment; a leftover temporary folder is harmless.
    private static void DeleteWhenFree(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The system clears its temporary folder.
        }
    }
}
