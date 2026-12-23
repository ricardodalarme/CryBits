namespace CryBits.Client.Interface;

/// <summary>
/// The refresh list of one screen: runs bound widget updates only when the bindings changed and writes a
/// widget only when its shown value differs.
/// </summary>
/// <remarks>
/// Every unchanged widget therefore costs one comparison and no allocation or property write. Calling
/// <see cref="Run"/> many times with the same binding version does no work at all.
/// </remarks>
public sealed class InterfaceRefresh
{
    private readonly List<IBinding> _bindings = [];
    private long _lastVersion = long.MinValue;
    private bool _forced = true;

    /// <summary>The number of bound widgets and lists.</summary>
    public int Count => _bindings.Count;

    /// <summary>Removes every binding and forces the next run to write all values again.</summary>
    public void Clear()
    {
        _bindings.Clear();
        _forced = true;
    }

    /// <summary>Forces the next run to refresh even when the binding version did not change.</summary>
    public void Reset() => _forced = true;

    /// <summary>Adds a text or placeholder binding.</summary>
    /// <param name="read">Reads the newest value.</param>
    /// <param name="write">Writes a changed value into the widget.</param>
    public void AddText(Func<string> read, Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        _bindings.Add(new TextBinding(read, write));
    }

    /// <summary>Adds a progress-bar percent binding.</summary>
    /// <param name="read">Reads the newest percent, from 0 to 100.</param>
    /// <param name="write">Writes a changed percent into the widget.</param>
    public void AddPercent(Func<double> read, Action<double> write)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        _bindings.Add(new PercentBinding(read, write));
    }

    /// <summary>Adds a visibility binding.</summary>
    /// <param name="read">Reads whether the widget is visible.</param>
    /// <param name="write">Writes a changed visibility into the widget.</param>
    public void AddVisible(Func<bool> read, Action<bool> write)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        _bindings.Add(new VisibleBinding(read, write));
    }

    /// <summary>Adds a list or custom refresh that runs on every binding version change.</summary>
    /// <param name="refresh">The refresh callback.</param>
    public void Add(Action refresh)
    {
        ArgumentNullException.ThrowIfNull(refresh);
        _bindings.Add(new ActionBinding(refresh));
    }

    /// <summary>Refreshes the bound widgets once for a binding version.</summary>
    /// <param name="version">The current <see cref="InterfaceBindings.Version"/>.</param>
    public void Run(long version)
    {
        if (!_forced && version == _lastVersion)
        {
            return;
        }

        _forced = false;
        _lastVersion = version;
        for (var index = 0; index < _bindings.Count; index++)
        {
            _bindings[index].Refresh();
        }
    }

    private interface IBinding
    {
        void Refresh();
    }

    private sealed class ActionBinding(Action refresh) : IBinding
    {
        public void Refresh() => refresh();
    }

    private sealed class TextBinding(Func<string> read, Action<string> write) : IBinding
    {
        private string? _last;
        private bool _written;

        public void Refresh()
        {
            string next = read();
            if (_written && string.Equals(next, _last, StringComparison.Ordinal))
            {
                return;
            }

            _written = true;
            _last = next;
            write(next);
        }
    }

    private sealed class PercentBinding(Func<double> read, Action<double> write) : IBinding
    {
        private double _last;
        private bool _written;

        public void Refresh()
        {
            double next = read();
            if (_written && next.Equals(_last))
            {
                return;
            }

            _written = true;
            _last = next;
            write(next);
        }
    }

    private sealed class VisibleBinding(Func<bool> read, Action<bool> write) : IBinding
    {
        private bool _last;
        private bool _written;

        public void Refresh()
        {
            bool next = read();
            if (_written && next == _last)
            {
                return;
            }

            _written = true;
            _last = next;
            write(next);
        }
    }
}
