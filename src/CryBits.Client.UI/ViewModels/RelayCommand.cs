using System.Windows.Input;

namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// A synchronous command that never throws from <see cref="ICommand.Execute"/>.
/// </summary>
/// <remarks>
/// The implementation is deliberately small and reflection-free: the delegate and the predicate are
/// supplied at construction, and the compiled binding resolves the property by name at build time.
/// </remarks>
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
/// <remarks>
/// <see cref="Execute"/> starts the task and observes it; it never blocks the UI thread and never becomes
/// <c>async void</c>. The operation reports an unexpected exception through the supplied handler, so a
/// fault becomes a screen error instead of an unobserved task.
/// </remarks>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onFault;
    private bool _isRunning;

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
    public bool IsRunning => _isRunning;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => !_isRunning && (_canExecute?.Invoke() ?? true);

    /// <inheritdoc />
    public void Execute(object? parameter) => _ = ExecuteAsync();

    /// <summary>Runs the operation, observing the task.</summary>
    /// <returns>The operation's task.</returns>
    public async Task ExecuteAsync()
    {
        if (_isRunning)
        {
            return;
        }

        _isRunning = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // A cancelled operation is a normal outcome: the screen was navigated away from.
        }
        catch (Exception exception)
        {
            _onFault?.Invoke(exception);
        }
        finally
        {
            _isRunning = false;
            RaiseCanExecuteChanged();
        }
    }

    /// <summary>Raises <see cref="CanExecuteChanged"/> after the predicate's inputs change.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
