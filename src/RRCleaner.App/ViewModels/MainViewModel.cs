using RRCleaner.App.Services;

namespace RRCleaner.App.ViewModels;

/// <summary>The window: the menu and the current page.</summary>
internal sealed class MainViewModel : ViewModel
{
    private readonly IComputer _computer;
    private ViewModel _page;
    private bool _isClosing;

    public MainViewModel(IComputer computer)
    {
        _computer = computer;
        Exclusions = new ExclusionsViewModel(computer);
        Selection = new SelectionViewModel(computer, Exclusions);
        Backups = new BackupsViewModel(computer, Selection);
        Backups.Finished += OnBackupFinished;
        Backups.Started += () => Notify(nameof(CanNavigate));
        Drivers = new DriversViewModel(computer);
        _page = Selection;

        ShowSelection = new Command(() => Page = Selection);
        Browsers = new BrowsersViewModel(Selection, ShowSelection);
        ShowBrowsers = new Command(() => OpenAsync(null));
        ShowExclusions = new Command(() => Page = Exclusions);
        ShowBackups = new Command(() =>
        {
            Backups.Refresh();
            Page = Backups;
        });
        ShowDrivers = new Command(() =>
        {
            Page = Drivers;
            return Drivers.CheckAsync();
        });
        Selection.Started += Start;
        foreach (var browser in Selection.Browsers)
        {
            browser.Opened += () => new Command(() => OpenAsync(browser)).Execute(null);
        }
    }

    public ExclusionsViewModel Exclusions { get; }

    public SelectionViewModel Selection { get; }

    public BrowsersViewModel Browsers { get; }

    public BackupsViewModel Backups { get; }

    public DriversViewModel Drivers { get; }

    public Command ShowSelection { get; }

    public Command ShowBrowsers { get; }

    public Command ShowExclusions { get; }

    public Command ShowBackups { get; }

    public Command ShowDrivers { get; }

    public ViewModel Page
    {
        get => _page;
        private set
        {
            var previous = _page;
            if (Set(ref _page, value))
            {
                (previous as IDisposable)?.Dispose();
                Notify(nameof(IsCleaning));
                Notify(nameof(CanNavigate));
                Notify(nameof(IsShowingBrowsers));
                Notify(nameof(IsShowingExclusions));
                Notify(nameof(IsShowingBackups));
                Notify(nameof(IsShowingDrivers));
            }
        }
    }

    public bool IsCleaning => Page is SelectionViewModel or AdministratorViewModel or PreviewViewModel or CleaningViewModel;

    /// <summary>False while something is being deleted, saved or restored.</summary>
    public bool CanNavigate => Page is not (CleaningViewModel { IsCleaning: true } or BackupsViewModel { IsWorking: true });

    public bool IsShowingBrowsers => Page is BrowsersViewModel;

    public bool IsShowingExclusions => Page is ExclusionsViewModel;

    public bool IsShowingBackups => Page is BackupsViewModel;

    public bool IsShowingDrivers => Page is DriversViewModel;

    /// <summary>
    /// Asks whether the window may close. While something is being deleted, saved or restored, it may not: the current
    /// item is finished or taken back first, then <paramref name="close"/> is called.
    /// </summary>
    public bool TryClose(Action close)
    {
        if (Page is BackupsViewModel { IsWorking: true } backups)
        {
            backups.Cancel.Execute(null);
            if (!_isClosing)
            {
                _isClosing = true;
                backups.Finished += close;
            }

            return false;
        }

        if (Page is not CleaningViewModel { IsCleaning: true } cleaning)
        {
            return true;
        }

        if (!cleaning.IsCancelling)
        {
            cleaning.Cancel.Execute(null);
        }

        if (!_isClosing)
        {
            _isClosing = true;
            cleaning.Finished += close;
        }

        return false;
    }

    private void OnBackupFinished()
    {
        Notify(nameof(CanNavigate));

        // A restoration brings other cookies, so the former selection no longer fits.
        foreach (var browser in Selection.Browsers.Where(browser => browser.SelectedSiteCount > 0))
        {
            browser.Reload.Execute(null);
        }
    }

    private Task OpenAsync(BrowserViewModel? browser)
    {
        Page = Browsers;
        return Browsers.ShowAsync(browser);
    }

    private void Start()
    {
        if (Selection.NeedsAdministrator)
        {
            Page = new AdministratorViewModel(StartPreview, () => Page = Selection);
        }
        else
        {
            StartPreview(withWindows: true);
        }
    }

    /// <param name="withWindows">Whether to ask for administrator rights if something selected needs them.</param>
    private void StartPreview(bool withWindows)
    {
        var preview = new PreviewViewModel(_computer, Selection, Exclusions, withWindows);
        preview.Closed += () => Page = Selection;
        preview.Confirmed += () => StartCleaning(preview);
        Page = preview;
        preview.Restart.Execute(null);
    }

    private void StartCleaning(PreviewViewModel preview)
    {
        var cleaning = new CleaningViewModel(_computer, preview.Groups, preview.Staying, preview.TakeHelper());
        cleaning.Finished += () =>
        {
            Notify(nameof(CanNavigate));

            // Sites without cookies must not stay selected, or a later run would delete new cookies unasked.
            foreach (var browser in Selection.Browsers.Where(browser => browser.SelectedSiteCount > 0))
            {
                browser.Reload.Execute(null);
            }
        };
        cleaning.Closed += () => Page = Selection;
        Page = cleaning;
        cleaning.Start.Execute(null);
    }
}

/// <summary>Replaces everything else if the program runs with administrator rights.</summary>
internal sealed class ElevatedViewModel : ViewModel;

/// <summary>Shown if the program is already running.</summary>
internal sealed class AlreadyRunningViewModel : ViewModel;
