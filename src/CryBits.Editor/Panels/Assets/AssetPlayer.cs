using CryBits.Editor.Audio;

namespace CryBits.Editor.Panels.Assets;

/// <summary>Plays the chosen sound or music file: play and stop, where it is and how loud.</summary>
public sealed class AssetPlayer : ViewModelBase
{
    private readonly IAudioOutput _output;
    private string? _file;
    private PcmSound? _sound;

    internal AssetPlayer(IAudioOutput output)
    {
        _output = output;
        PlayCommand = new RelayCommand(PlayOrStop, () => _file is not null);
    }

    /// <summary>Plays from the chosen place, or stops.</summary>
    public RelayCommand PlayCommand { get; }

    /// <summary>Whether a sound file is chosen.</summary>
    public bool HasSound => _file is not null;

    /// <summary>Whether it is being heard.</summary>
    public bool IsPlaying { get; private set; }

    /// <summary>What the button says.</summary>
    public string PlayText => IsPlaying ? "Stop" : "Play";

    /// <summary>Why it cannot be played, or empty.</summary>
    public string Error { get; private set; } = string.Empty;

    /// <summary>How long it is, in seconds; 1 until it was first read.</summary>
    public double Length => _sound?.Length.TotalSeconds ?? 1;

    /// <summary>Where it is, in seconds. Setting it moves there.</summary>
    public double Position
    {
        get;
        set
        {
            // The slider also writes back what it was just given.
            if (Math.Abs(value - field) < 0.001)
            {
                return;
            }

            field = Math.Clamp(value, 0, Length);
            if (IsPlaying)
            {
                _output.Position = TimeSpan.FromSeconds(field);
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(TimeText));
        }
    }

    /// <summary>The place and the length, in words.</summary>
    public string TimeText =>
        _sound is null
            ? string.Empty
            : FormattableString.Invariant($"{Position:0.0} of {_sound.Length.TotalSeconds:0.0} s");

    /// <summary>From 0 to 100.</summary>
    public double Volume
    {
        get => Math.Round(_output.Volume * 100);
        set
        {
            _output.Volume = value / 100;
            OnPropertyChanged();
        }
    }

    /// <summary>Takes another file, stopping what plays.</summary>
    /// <param name="file">The file, or <see langword="null"/> when what is chosen is not a sound.</param>
    internal void Show(string? file)
    {
        if (file == _file)
        {
            return;
        }

        Stop();
        (_file, _sound, Error) = (file, null, string.Empty);
        Position = 0;
        PlayCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Stops the sound.</summary>
    internal void Stop()
    {
        if (IsPlaying)
        {
            _output.Stop();
            SetPlaying(false);
        }
    }

    /// <summary>Follows the sound; called while the panel is shown.</summary>
    internal void Advance()
    {
        if (!IsPlaying)
        {
            return;
        }

        if (!_output.IsPlaying)
        {
            SetPlaying(false);
            Position = 0;
            return;
        }

        var now = _output.Position.TotalSeconds;
        IsPlaying = false;
        Position = now;
        IsPlaying = true;
    }

    private void PlayOrStop()
    {
        if (IsPlaying)
        {
            Stop();
            return;
        }

        try
        {
            _sound ??= PcmSound.Decode(File.ReadAllBytes(_file!));
            var from = Position < Length - 0.05 ? Position : 0;
            _output.Play(_sound);
            _output.Position = TimeSpan.FromSeconds(from);
            Error = string.Empty;
            SetPlaying(true);
            Position = from;
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or IOException)
        {
            Error = exception.Message;
        }

        OnPropertyChanged(string.Empty);
    }

    private void SetPlaying(bool playing)
    {
        IsPlaying = playing;
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(PlayText));
    }
}
