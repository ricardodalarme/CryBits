using System.Text;

namespace CryBits.Client.Chat;

/// <summary>The newest lines of the chat box and the large notice in the middle of the screen.</summary>
public sealed class ChatLog(Action changed)
{
    // The HUD chat label holds six lines of about 24 characters in the starter screen. Older messages
    // are dropped from what is shown so the newest lines stay visible inside the fixed chat box.
    private const int LineBudget = 6;
    private const int CharactersPerLine = 24;

    private readonly List<string> _lines = [];
    private string _notice = string.Empty;
    private long _noticeUntil;

    /// <summary>Adds a line.</summary>
    /// <param name="line">The line.</param>
    public void Add(string line)
    {
        lock (_lines)
        {
            _lines.Add(line);
            if (_lines.Count > 8)
            {
                _lines.RemoveAt(0);
            }
        }

        changed();
    }

    /// <summary>Drops every line and the notice, so nothing of one character is read by the next.</summary>
    public void Clear()
    {
        lock (_lines)
        {
            _lines.Clear();
        }

        _notice = string.Empty;
        _noticeUntil = 0;
        changed();
    }

    /// <summary>The newest lines that fit inside the chat window, oldest first, joined by newlines.</summary>
    public string Text()
    {
        lock (_lines)
        {
            if (_lines.Count == 0)
            {
                return string.Empty;
            }

            int start = _lines.Count;
            int lines = 0;
            for (int index = _lines.Count - 1; index >= 0; index--)
            {
                int needed = Math.Max(1, (_lines[index].Length + CharactersPerLine - 1) / CharactersPerLine);
                if (start < _lines.Count && lines + needed > LineBudget)
                {
                    break;
                }

                lines += needed;
                start = index;
            }

            var text = new StringBuilder();
            for (int index = start; index < _lines.Count; index++)
            {
                if (text.Length > 0)
                {
                    text.Append('\n');
                }

                text.Append(_lines[index]);
            }

            return text.ToString();
        }
    }

    /// <summary>Shows a large message in the middle of the screen for a while.</summary>
    /// <param name="text">The message.</param>
    /// <param name="seconds">How long it stays.</param>
    public void Announce(string text, double seconds = 3)
    {
        _notice = text;
        changed();
        _noticeUntil = Environment.TickCount64 + (long)(seconds * 1000);
    }

    /// <summary>The notice on screen, or empty.</summary>
    public string Notice => Environment.TickCount64 < _noticeUntil ? _notice : string.Empty;

    // Says once that the notice ran out, so the screen is redrawn without it.
    internal bool Expire()
    {
        if (_noticeUntil == 0 || Environment.TickCount64 < _noticeUntil)
        {
            return false;
        }

        _noticeUntil = 0;
        _notice = string.Empty;
        return true;
    }
}
