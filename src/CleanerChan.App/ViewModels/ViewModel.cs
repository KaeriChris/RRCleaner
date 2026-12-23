using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace CleanerChan.App.ViewModels;

internal abstract class ViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Returns whether the value was new.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Notify(name);
        return true;
    }

    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Tells the view to read all properties again.</summary>
    protected void NotifyAll() => Notify("");
}

internal sealed class Command(Func<Task> execute) : ICommand
{
    public Command(Action execute)
        : this(() =>
        {
            execute();
            return Task.CompletedTask;
        })
    {
    }

    // Buttons are disabled through IsEnabled, so this never changes.
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    // Not awaited anywhere, so an error ends the program instead of getting lost.
    public async void Execute(object? parameter) => await execute();
}
