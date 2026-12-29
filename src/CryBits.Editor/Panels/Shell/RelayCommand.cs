using System.Windows.Input;

namespace CryBits.Editor.Panels.Shell;

/// <summary>
/// A synchronous command that never throws from <see cref="ICommand.Execute"/>.
/// </summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    /// <summary>Creates a command.</summary>
    /// <param name="execute">The action to run.</param>
    /// <param name="canExecute">The predicate that decides whether the command is enabled, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="execute"/> is <see langword="null"/>.</exception>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter) => _execute();

    /// <summary>Raises <see cref="CanExecuteChanged"/> after the predicate's inputs change.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// A command that runs an asynchronous operation once at a time.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onFault;

    /// <summary>Creates the command.</summary>
    /// <param name="execute">The asynchronous operation.</param>
    /// <param name="canExecute">The predicate that decides whether the command is enabled, or <see langword="null"/>.</param>
    /// <param name="onFault">The handler for an unexpected exception, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="execute"/> is <see langword="null"/>.</exception>
    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onFault = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
        _onFault = onFault;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <summary>Returns whether an operation is running.</summary>
    public bool IsRunning { get; private set; }

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => !IsRunning && (_canExecute?.Invoke() ?? true);

    /// <inheritdoc />
    public void Execute(object? parameter) => _ = ExecuteAsync();

    /// <summary>Runs the operation, observing the task.</summary>
    /// <returns>The operation's task.</returns>
    public async Task ExecuteAsync()
    {
        if (IsRunning)
        {
            return;
        }

        IsRunning = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // A cancelled operation is a normal outcome: a newer request replaced it.
        }
        catch (Exception exception)
        {
            _onFault?.Invoke(exception);
        }
        finally
        {
            IsRunning = false;
            RaiseCanExecuteChanged();
        }
    }

    /// <summary>Raises <see cref="CanExecuteChanged"/> after the predicate's inputs change.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
