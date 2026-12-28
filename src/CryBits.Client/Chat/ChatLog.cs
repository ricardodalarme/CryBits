using System.Globalization;
using System.Text;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;

namespace CryBits.Client.Chat;

/// <summary>A tab of the chat box.</summary>
public enum ChatTab
{
    /// <summary>Everything.</summary>
    All = 0,

    /// <summary>What players and characters say.</summary>
    Talk = 1,

    /// <summary>Private lines.</summary>
    Private = 2,

    /// <summary>What the game tells: fights, rewards and notices.</summary>
    Game = 3,
}

/// <summary>The newest lines of the chat box, its tabs, and the large notice in the middle of the screen.</summary>
public sealed class ChatLog(Action changed) : IScreenMessages
{
    // The HUD chat label holds eight lines of about 30 characters in the starter screen.
    private const int LineBudget = 8;
    private const int CharactersPerLine = 30;
    private const int Kept = 100;

    private readonly List<Entry> _lines = [];
    private readonly HashSet<ChatTab> _unread = [];
    private ChatTab _tab;
    private long _noticeUntil;

    private readonly record struct Entry(ChatTab Tab, string Text, LookTint Color, Guid[] Items);

    /// <summary>The tab on screen.</summary>
    public ChatTab Tab
    {
        get => _tab;
        set
        {
            _tab = value;
            _unread.Remove(value);
            changed();
        }
    }

    /// <summary>Whether a tab got lines of players while another one was on screen.</summary>
    /// <param name="tab">The tab.</param>
    public bool IsUnread(ChatTab tab) => _unread.Contains(tab);

    /// <summary>Adds a line of the game itself.</summary>
    /// <param name="line">The line.</param>
    public void Add(string line) => Add(ChatTab.Game, line, LookTint.White, []);

    /// <summary>Answers what the player just did, on the tab they are looking at.</summary>
    /// <param name="line">The line.</param>
    public void Tell(string line) => Add(_tab == ChatTab.All ? ChatTab.Game : _tab, line, LookTint.White, []);

    /// <summary>Adds a line.</summary>
    /// <param name="tab">The tab it belongs to.</param>
    /// <param name="line">The line, as the player reads it.</param>
    /// <param name="color">The colour of its channel.</param>
    /// <param name="items">The items it links to.</param>
    public void Add(ChatTab tab, string line, LookTint color, Guid[] items)
    {
        lock (_lines)
        {
            _lines.Add(new Entry(tab, line, color, items));
            if (_lines.Count > Kept)
            {
                _lines.RemoveAt(0);
            }
        }

        if (tab != ChatTab.Game && _tab != ChatTab.All && _tab != tab)
        {
            _unread.Add(tab);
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

        _unread.Clear();
        _tab = ChatTab.All;
        Notice = string.Empty;
        _noticeUntil = 0;
        changed();
    }

    /// <summary>The newest lines of the tab that fit inside the chat window, oldest first.</summary>
    public string Text()
    {
        var text = new StringBuilder();
        foreach (var entry in Shown())
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            if (entry.Color == LookTint.White)
            {
                text.Append(entry.Text);
            }
            else
            {
                text.Append(
                        CultureInfo.InvariantCulture,
                        $"[Red={entry.Color.R}][Green={entry.Color.G}][Blue={entry.Color.B}]"
                    )
                    .Append(entry.Text)
                    .Append("[/Blue][/Green][/Red]");
            }
        }

        return text.ToString();
    }

    /// <summary>The items the lines on screen link to, newest first, each once.</summary>
    public IEnumerable<Guid> Linked() =>
        Shown().AsEnumerable().Reverse().SelectMany(static entry => entry.Items).Distinct();

    private List<Entry> Shown()
    {
        var shown = new List<Entry>();
        var lines = 0;
        lock (_lines)
        {
            for (var index = _lines.Count - 1; index >= 0; index--)
            {
                var entry = _lines[index];
                if (_tab != ChatTab.All && entry.Tab != _tab)
                {
                    continue;
                }

                var needed = Math.Max(1, (entry.Text.Length + CharactersPerLine - 1) / CharactersPerLine);
                if (shown.Count > 0 && lines + needed > LineBudget)
                {
                    break;
                }

                lines += needed;
                shown.Add(entry);
            }
        }

        shown.Reverse();
        return shown;
    }

    /// <summary>Shows a large message in the middle of the screen for a while.</summary>
    /// <param name="text">The message.</param>
    /// <param name="seconds">How long it stays.</param>
    public void Announce(string text, double seconds = 3)
    {
        Notice = text;
        changed();
        _noticeUntil = Environment.TickCount64 + (long)(seconds * 1000);
    }

    /// <summary>The notice on screen, or empty.</summary>
    public string Notice
    {
        get => Environment.TickCount64 < _noticeUntil ? field : string.Empty;
        private set;
    } = string.Empty;

    // Says once that the notice ran out, so the screen is redrawn without it.
    internal bool Expire()
    {
        if (_noticeUntil == 0 || Environment.TickCount64 < _noticeUntil)
        {
            return false;
        }

        _noticeUntil = 0;
        Notice = string.Empty;
        return true;
    }
}
