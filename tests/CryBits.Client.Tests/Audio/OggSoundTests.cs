using CryBits.Client.Audio;
using CryBits.Core.Ids;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;

namespace CryBits.Client.Tests.Audio;

/// <summary>Ogg Vorbis files play: half a second of a stereo tone at 22,050 samples a second.</summary>
public sealed class OggSoundTests
{
    private static byte[] Tone => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "tone.ogg"));

    [Fact]
    public void Reads_the_samples_of_an_ogg_file()
    {
        var sound = new OggSound(Tone);
        var total = 0;
        var loud = false;
        for (byte[] part = sound.Read(loop: false); part.Length > 0; part = sound.Read(loop: false))
        {
            total += part.Length;
            loud |= part.Any(static value => value != 0);
        }

        Assert.Equal((22050, 2), (sound.SampleRate, sound.Channels));
        Assert.InRange(total, 22050 * 2 * 2 * 4 / 10, 22050 * 2 * 2 * 6 / 10);
        Assert.True(loud);
    }

    [Fact]
    public void A_looping_read_starts_over_at_the_end()
    {
        var sound = new OggSound(Tone);
        for (var part = 0; part < 20; part++)
        {
            Assert.NotEmpty(sound.Read(loop: true));
        }
    }

    [Fact]
    public void A_wav_file_is_not_taken_for_ogg() => Assert.False(OggSound.Matches("RIFF....WAVE"u8));

    [Fact]
    public void An_ogg_track_plays_as_music()
    {
        SkipWithoutAudio();
        var track = new AssetId(Guid.Parse("a7a50000-0000-4000-8000-000000000201"));
        using var board = new SoundBoard(
            Path.Combine(Path.GetTempPath(), "nonexistent-crybits-audio"), 0f, id => id == track ? Tone : null);
        Assert.False(board.IsMusicPlaying);

        board.Music(track, MusicFade.Seconds);
        FrameworkDispatcher.Update();

        Assert.True(board.IsMusicPlaying);
    }

    [Fact]
    public void Music_ogg_in_the_audio_folder_is_the_default_track_and_bad_files_are_skipped()
    {
        SkipWithoutAudio();
        DirectoryInfo folder = Directory.CreateTempSubdirectory("crybits-audio");
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, "bad.ogg"), [.. "OggSnot really"u8]);
            File.WriteAllBytes(Path.Combine(folder.FullName, "bad.wav"), [.. "RIFFnot really"u8]);
            File.WriteAllBytes(Path.Combine(folder.FullName, "music.ogg"), Tone);

            using var board = new SoundBoard(folder.FullName, 0f);
            FrameworkDispatcher.Update();

            Assert.True(board.IsMusicPlaying);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void SkipWithoutAudio()
    {
        try
        {
            using SoundEffectInstance probe = OggSound.Stream(Tone);
        }
        catch (Exception exception) when (exception is NoAudioHardwareException or DllNotFoundException or TypeInitializationException)
        {
            Assert.Skip("This machine has no audio device.");
        }
    }
}
