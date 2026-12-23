namespace RRCleaner.App.ViewModels;

/// <summary>Explains the question that Windows is about to ask.</summary>
internal sealed class AdministratorViewModel(Action<bool> goOn, Action goBack) : ViewModel
{
    /// <summary>Lets Windows ask for administrator rights.</summary>
    public Command Continue { get; } = new(() => goOn(true));

    /// <summary>Goes on without the targets that need administrator rights.</summary>
    public Command LeaveOut { get; } = new(() => goOn(false));

    public Command Back { get; } = new(goBack);
}
