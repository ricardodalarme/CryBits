using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Animations;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using CryBits.Rendering.DrawLists;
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
            using var provider = Build(out var shell);
            await shell.Projects.NewProjectAsync(game, ct);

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
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            var written = File.ReadAllText(manifest);

            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.Pattern = module.Patterns.Single(pattern => pattern.Kind == SheetPatternKind.RpgMakerSingle);
            module.SelectedClip = "idle";
            module.Advance();
            module.StepCommand.Execute(null);

            Assert.False(shell.Checking.IsDirty);
            var before = module.Shown!;

            module.CutCommand.Execute(null);

            Assert.True(shell.Checking.IsDirty);
            Assert.Contains("walk (4)", module.Summary, StringComparison.Ordinal);
            shell.UndoCommand.Execute(null);
            Assert.False(shell.Checking.IsDirty);
            Assert.Equal(before.Frames, module.Shown!.Frames);
            shell.RedoCommand.Execute(null);
            var cut = module.Shown!;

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
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            var others = SheetPatterns.Read(module.Shown!).ToDictionary(clip => clip.Name);

            module.NewName = "Sit";
            module.AddClipCommand.Execute(null);
            module.AddStepCommand.Execute(null);
            // The knight faces down on the third row: its third picture moves every direction to column three.
            module.PickPicture(33, 33);
            module.Milliseconds = 500;
            module.EarlierCommand.Execute(null);
            module.Repeats = false;

            Assert.Equal("sit", module.SelectedClip);
            Assert.Equal([500, 333], module.Steps.Select(step => step.Milliseconds));
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Shown!.Id);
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

            module.DirectionCount = 8;
            Assert.Equal(8, module.Facings.Count);
            module.DirectionCount = 4;
            Assert.Equal(
                sit.Directions.SelectMany(direction => direction),
                SheetPatterns
                    .Read(module.Shown!)
                    .Single(clip => clip.Name == "sit")
                    .Directions.SelectMany(direction => direction)
            );

            module.NewName = "rest";
            module.RenameClipCommand.Execute(null);
            Assert.Contains("rest", module.Clips);
            module.DeleteClipCommand.Execute(null);
            Assert.DoesNotContain("rest", module.Clips);
            module.SelectedClip = "idle";
            Assert.False(module.DeleteClipCommand.CanExecute(null));
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task The_preview_wears_equipment_and_says_which_layers_do_not_match() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");

            Assert.Single(module.Layers);
            module.SelectedLook = module.Looks.First(look =>
                look.Look?.Layers.Any(layer => layer.Sheet == module.SelectedSheet.Id) == true
            );
            var dressed = module.Layers.Count;
            module.Wearables.First().IsWorn = true;

            Assert.True(module.Layers.Count > dressed);
            Assert.False(shell.Checking.IsDirty);

            module.NewName = "sit";
            module.AddClipCommand.Execute(null);

            Assert.Contains(module.Report, line => line.Contains("has no sit", StringComparison.Ordinal));
            // What was worn stays worn after an edit.
            Assert.True(module.Wearables.First().IsWorn);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task A_side_can_be_the_mirror_of_the_other_and_stays_so_after_a_reopen() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            Assert.False(module.MirrorCommand.CanExecute(null));
            module.SelectedFacing = module.Facings.Single(facing => facing.Name == "Left");

            module.MirrorCommand.Execute(null);

            Assert.All(module.Steps, step => Assert.True(step.Mirrored));
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);
            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Shown!.Id);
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
            using var provider = Build(out var shell);
            await shell.Projects.NewProjectAsync(game, ct);
            await shell.Assets.ImportAssetAsync(Picture("gaps.png", 54, 72), AssetUse.Character);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.Pattern = module.Patterns.Single(pattern => pattern.Kind == SheetPatternKind.Walk3x4);
            module.Edge = 1;
            module.Gap = 2;

            module.CutCommand.Execute(null);

            Assert.Contains("16×16", module.Summary, StringComparison.Ordinal);
            module.SelectedClip = "idle";
            // A click in the gap does nothing; one on the second picture of the third row takes it.
            var before = module.Shown!.Frames;
            module.PickPicture(18, 40);
            Assert.Equal(before, module.Shown.Frames);
            module.PickPicture(20, 40);
            Assert.Contains(module.Shown.Frames, frame => (frame.X, frame.Y) == (19, 37));
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);
        });

    [Fact]
    public Task The_boxes_keep_showing_their_choice_after_the_sheet_changes() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            shell.SelectedModule = module;
            var window = new ShellWindow
            {
                DataContext = shell,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            // The spider has other animations than the knight, so the list is refilled.
            foreach (var sheet in new[] { "knight.png", "spider.png", "look-armor.png", "knight.png" })
            {
                module.SelectedSheet = module.Sheets.Single(entry => entry.Name == sheet);
                AvaloniaTestHost.Pump();
                foreach (var name in new[] { "Animation", "Facing", "Class look", "Directions" })
                {
                    Assert.True(Box(window, name).SelectedItem is not null, $"{name} is blank for {sheet}");
                }
            }

            module.NewName = "sit";
            module.AddClipCommand.Execute(null);
            AvaloniaTestHost.Pump();
            Assert.Equal("sit", Box(window, "Animation").SelectedItem);
            window.Close();
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task Changing_the_speed_of_a_body_says_which_layers_now_drift() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.SelectedClip = "attack";

            module.Milliseconds = 500;

            Assert.Contains(module.Report, line =>
                line.Contains("look-weapon-sword.png): attack runs at a different speed.", StringComparison.Ordinal)
            );
            Assert.Contains("own animations", module.Report[0], StringComparison.Ordinal);
            Directory.Delete(game, recursive: true);
        });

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
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.SelectedClip = "attack";
            module.Repeats = false;
            var effect = module.Effects[1];
            var sound = module.Sounds[1];

            module.SelectedNext = "walk";
            module.SelectedStep = 1;
            module.HitHere = true;
            module.SoundHere = true;
            module.SelectedSound = sound;
            module.SelectedEffect = effect;

            Assert.Equal("hit, sound, effect", module.Steps[1].Marks);
            module.EarlierCommand.Execute(null);
            Assert.Equal("hit, sound, effect", module.Steps[0].Marks);
            Assert.True(module.HitHere);
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Shown!.Id);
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

            module.SelectedClip = "walk";
            module.NewName = "stroll";
            module.RenameClipCommand.Execute(null);
            module.SelectedClip = "attack";
            Assert.Equal("stroll", module.SelectedNext);
            module.SelectedClip = "stroll";
            module.DeleteClipCommand.Execute(null);
            module.SelectedClip = "attack";
            Assert.Equal("Nothing", module.SelectedNext);
            DeleteWhenFree(game);
        });

    [Fact]
    public Task Hand_and_head_points_are_set_saved_and_stay_with_their_picture() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.SelectedClip = "attack";
            module.SelectedStep = 1;
            var picture = module.StepPicture!.Value;
            Assert.False(module.HasOwnAnchor);

            module.PlacePoint(3, 5);
            Assert.Equal((3, 5), module.StepAnchor);
            module.Milliseconds = 500;
            Assert.Equal((3, 5), module.StepAnchor);
            module.SelectedPoint = "Head";
            module.PlacePoint(7, 1);
            module.CopyPointCommand.Execute(null);
            module.SelectedStep = 0;
            Assert.Equal((7, 1), module.StepAnchor);
            await shell.Projects.SaveAsync(ct);
            Assert.Equal("Saved.", shell.StatusMessage);

            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.Shown!.Id).SpriteSheet!;
            Assert.Equal((3, 5), saved.AnchorOn(picture, AnchorPoint.Hand));
            Assert.Equal((7, 1), saved.AnchorOn(picture, AnchorPoint.Head));

            module.SelectedStep = 1;
            module.SelectedPoint = "Hand";
            module.RemovePointCommand.Execute(null);
            Assert.False(module.HasOwnAnchor);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task The_character_walks_on_a_chosen_map() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.SelectedClip = "walk";
            module.SelectedLook = module.Looks[1];
            module.IsPlaying = false;
            module.ShowOnMap = true;
            module.SelectedMap = module.MapPicks[1];
            var map = module.MapPreview;

            Assert.NotNull(map.BuildFrame(640, 360));
            var first = map.Character().OfType<DrawSprite>().ToArray();
            module.IsPlaying = true;
            for (var tick = 0; tick < 8; tick++)
            {
                module.Advance();
            }

            var later = map.Character().OfType<DrawSprite>().ToArray();

            // Body and hair, moving down together.
            Assert.Equal(2, first.Length);
            Assert.True(later[0].Destination.Y > first[0].Destination.Y);
            Assert.Equal(
                later[0].Destination.Y - first[0].Destination.Y,
                later[1].Destination.Y - first[1].Destination.Y
            );

            map.SelectTile(40, 40);
            Assert.NotEqual(later[0].Destination.X, map.Character().OfType<DrawSprite>().First().Destination.X);
            Directory.Delete(game, recursive: true);
        });

    [Fact]
    public Task Many_pictures_become_a_character_sheet() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var ct = TestContext.Current.CancellationToken;
            var game = StarterGameCopy.Create();
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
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

            Assert.Equal("hero.png", module.SelectedSheet!.Name);
            Assert.Contains("walk left is right, mirrored.", module.Status, StringComparison.Ordinal);
            var saved = EditorProjects.Open(game).Snapshot.Assets.Get(module.SelectedSheet.Id);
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
            using var provider = Build(out var shell);
            await shell.Projects.OpenProjectAsync(game, ct);
            var module = shell.Modules.OfType<AnimationsViewModel>().Single();
            shell.SelectedModule = module;
            module.SelectedSheet = module.Sheets.Single(sheet => sheet.Name == "knight.png");
            module.SelectedLook = module.Looks[1];
            module.Wearables.First().IsWorn = true;
            module.ShowOnMap = true;

            var window = new ShellWindow
            {
                DataContext = shell,
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();
            using var frame = window.CaptureRenderedFrame();
            if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is { } folder)
            {
                frame!.Save(
                    Path.Combine(folder, "animations.png"),
                    new Avalonia.Media.Imaging.PngBitmapEncoderOptions()
                );
            }

            Assert.NotNull(frame);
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

    private ServiceProvider Build(out ShellViewModel shell)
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
        services.AddSingleton<ShellViewModel>();
        var provider = services.BuildServiceProvider();
        shell = provider.GetRequiredService<ShellViewModel>();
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
