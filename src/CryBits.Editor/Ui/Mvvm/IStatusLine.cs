namespace CryBits.Editor.Ui.Mvvm;

/// <summary>The window's status line, where a control says what it could not take.</summary>
public interface IStatusLine
{
    /// <summary>The message shown.</summary>
    string StatusMessage { set; }
}
