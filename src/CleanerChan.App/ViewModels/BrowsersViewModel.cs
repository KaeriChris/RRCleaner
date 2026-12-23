namespace CleanerChan.App.ViewModels;

/// <summary>The page with the cookies of one browser at a time.</summary>
internal sealed class BrowsersViewModel(SelectionViewModel selection, Command back) : ViewModel
{
    private BrowserViewModel? _active;

    public SelectionViewModel Selection => selection;

    /// <summary>Leads to the start page.</summary>
    public Command Back => back;

    /// <summary>Null if no supported browser is installed.</summary>
    public BrowserViewModel? Active
    {
        get => _active;
        private set => Set(ref _active, value);
    }

    /// <summary>Shows a browser, or the last one if none is given.</summary>
    public Task ShowAsync(BrowserViewModel? browser = null)
    {
        browser ??= Active ?? (selection.HasBrowsers ? selection.Browsers[0] : null);
        foreach (var other in selection.Browsers)
        {
            other.IsActive = other == browser;
        }

        Active = browser;

        // Reads again each time, because the browser may have been opened or closed meanwhile.
        return browser?.LoadAsync() ?? Task.CompletedTask;
    }
}
