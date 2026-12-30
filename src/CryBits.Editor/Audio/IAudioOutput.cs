namespace CryBits.Editor.Audio;

/// <summary>Plays one sound at a time on the computer's speakers.</summary>
public interface IAudioOutput : IDisposable
{
    /// <summary>Whether a sound is being heard.</summary>
    bool IsPlaying { get; }

    /// <summary>How far into the sound it is.</summary>
    TimeSpan Position { get; set; }

    /// <summary>From 0, silent, to 1.</summary>
    double Volume { get; set; }

    /// <summary>Stops what is playing and plays a sound from its start.</summary>
    /// <exception cref="InvalidOperationException">There is no way to play sounds on this computer.</exception>
    void Play(PcmSound sound);

    /// <summary>Stops.</summary>
    void Stop();
}
