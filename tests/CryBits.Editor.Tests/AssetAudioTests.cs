using System.Buffers.Binary;
using CryBits.Editor.Audio;
using CryBits.Editor.Panels.Assets;
using CryBits.Editor.Panels.Shell;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>Hearing the sounds in Assets. The speakers are replaced, so no device is needed.</summary>
public sealed class AssetAudioTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();
    private readonly string _recent = Path.Combine(Path.GetTempPath(), $"crybits-audio-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        Directory.Delete(_game, recursive: true);
        File.Delete(_recent);
    }

    [Fact]
    public void Every_sound_of_the_starter_game_is_read()
    {
        var files = Directory
            .EnumerateFiles(_game, "*", SearchOption.AllDirectories)
            .Where(static file => Path.GetExtension(file) is ".wav" or ".ogg")
            .ToArray();

        Assert.NotEmpty(files);
        Assert.All(files, file => Assert.True(PcmSound.Decode(File.ReadAllBytes(file)).Length > TimeSpan.Zero));
    }

    [Fact]
    public void A_wav_file_is_read_as_stored_and_a_broken_one_is_refused()
    {
        var file = new byte[44 + 16000];
        "RIFF"u8.CopyTo(file);
        "WAVEfmt "u8.CopyTo(file.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(24), 8000);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(34), 16);
        "data"u8.CopyTo(file.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(40), 16000);

        var sound = PcmSound.Decode(file);

        Assert.Equal(TimeSpan.FromSeconds(1), sound.Length);
        Assert.Throws<InvalidDataException>(() => PcmSound.Decode("OggSnothing"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => PcmSound.Decode([1, 2, 3]));
    }

    [Fact]
    public Task A_sound_is_played_stopped_moved_in_and_made_quieter() =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            var speakers = new FakeSpeakers();
            var services = new ServiceCollection();
            services.AddSingleton(
                new EditorShellOptions { ValidationDebounce = TimeSpan.Zero, RecentProjectsFile = _recent }
            );
            services.AddSingleton<IEditorDialogs>(new FakeEditorDialogs());
            services.AddSingleton<IAudioOutput>(speakers);
            services.AddSingleton<EditorViewModel>();
            using var provider = services.BuildServiceProvider();
            var editor = provider.GetRequiredService<EditorViewModel>();
            await editor.OpenProjectAsync(_game, TestContext.Current.CancellationToken);
            var shell = editor.Workspace!;
            var module = shell.Modules.OfType<AssetsViewModel>().Single();
            var player = module.Details.Player;

            module.Selected = module.Rows.First(row => !row.IsSound);
            Assert.False(player.HasSound);

            module.Selected = module.Rows.First(row => row.IsSound);
            Assert.True(player.HasSound);
            player.PlayCommand.Execute(null);
            Assert.Empty(player.Error);
            Assert.True(player.IsPlaying);
            player.Volume = 50;
            player.Position = player.Length / 2;
            Assert.Equal(0.5, speakers.Volume);
            Assert.Equal(player.Position, speakers.Position.TotalSeconds, 3);

            module.Selected = module.Rows.Last(row => row.IsSound);
            Assert.False(speakers.IsPlaying);
            Assert.False(player.IsPlaying);
            Assert.Equal(0, player.Position);
        });

    private sealed class FakeSpeakers : IAudioOutput
    {
        public bool IsPlaying { get; private set; }

        public TimeSpan Position { get; set; }

        public double Volume { get; set; } = 1;

        public void Play(PcmSound sound) => IsPlaying = true;

        public void Stop() => IsPlaying = false;

        public void Dispose() => Stop();
    }
}
