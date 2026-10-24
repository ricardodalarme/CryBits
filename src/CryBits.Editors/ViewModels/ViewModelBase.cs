using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace CryBits.Editors.ViewModels;

/// <summary>
/// Base class for editor view models: a small, allocation-light <see cref="INotifyPropertyChanged"/>
/// implementation with no source generator and no reflection.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raises <see cref="PropertyChanged"/> for one property.</summary>
    /// <param name="propertyName">The property name; supplied by the compiler.</param>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>Assigns a backing field and raises the change notification when the value differs.</summary>
    /// <typeparam name="T">The property type.</typeparam>
    /// <param name="field">The backing field, by reference.</param>
    /// <param name="value">The new value.</param>
    /// <param name="propertyName">The property name; supplied by the compiler.</param>
    /// <returns><see langword="true"/> when the value changed.</returns>
    protected bool SetProperty<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
