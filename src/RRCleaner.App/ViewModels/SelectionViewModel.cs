using RRCleaner.App.Services;
using RRCleaner.Core.Browsers;

namespace RRCleaner.App.ViewModels;

/// <summary>The start page. It holds everything the user has selected for the next preview.</summary>
internal sealed class SelectionViewModel : ViewModel
{
    private readonly ExclusionsViewModel _exclusions;
    private bool _isTempSelected = true;
    private bool _areCrashReportsSelected = true;
    private bool _isRecycleBinSelected;
    private bool _isWindowsTempSelected = true;
    private bool _areWindowsCrashReportsSelected = true;
    private bool _areWindowsUpdatesSelected = true;

    public SelectionViewModel(IComputer computer, ExclusionsViewModel exclusions)
    {
        _exclusions = exclusions;
        Start = new Command(() => Started?.Invoke());
        Browsers =
        [
            .. from browser in Enum.GetValues<Browser>()
               let profiles = computer.FindProfiles(browser)
               where profiles.Count > 0
               select new BrowserViewModel(browser, profiles, computer, exclusions),
        ];
        foreach (var browser in Browsers)
        {
            browser.SelectionChanged += NotifyAll;
        }

        exclusions.Changed += NotifyAll;
    }

    /// <summary>Raised when the user asks for the preview.</summary>
    public event Action? Started;

    public Command Start { get; }

    public IReadOnlyList<BrowserViewModel> Browsers { get; }

    public bool HasBrowsers => Browsers.Count > 0;

    public bool IsTempSelected
    {
        get => _isTempSelected;
        set => Select(ref _isTempSelected, value);
    }

    /// <summary>Reports about crashed programs of the user.</summary>
    public bool AreCrashReportsSelected
    {
        get => _areCrashReportsSelected;
        set => Select(ref _areCrashReportsSelected, value);
    }

    public bool IsRecycleBinSelected
    {
        get => _isRecycleBinSelected;
        set => Select(ref _isRecycleBinSelected, value);
    }

    public bool IsWindowsTempSelected
    {
        get => _isWindowsTempSelected;
        set => Select(ref _isWindowsTempSelected, value);
    }

    public bool AreWindowsCrashReportsSelected
    {
        get => _areWindowsCrashReportsSelected;
        set => Select(ref _areWindowsCrashReportsSelected, value);
    }

    /// <summary>Files that Windows Update no longer needs.</summary>
    public bool AreWindowsUpdatesSelected
    {
        get => _areWindowsUpdatesSelected;
        set => Select(ref _areWindowsUpdatesSelected, value);
    }

    public bool NeedsAdministrator => IsWindowsTempSelected || AreWindowsCrashReportsSelected || AreWindowsUpdatesSelected;

    public string Hint => NeedsAdministrator
        ? "Für die Windows-Dateien fragt Windows nach Adminrechten."
        : "Dafür sind keine Adminrechte nötig.";

    public bool AreExclusionsBroken => _exclusions.IsBroken;

    public bool CanStart => !AreExclusionsBroken && SelectedCount > 0;

    public string Title => SelectedCount == 0
        ? "Nichts ausgewählt"
        : $"{Texts.Count(SelectedCount, "Bereich", "Bereiche")} ausgewählt";

    private int SelectedCount =>
        new[]
        {
            IsTempSelected, AreCrashReportsSelected, IsRecycleBinSelected, IsWindowsTempSelected, AreWindowsCrashReportsSelected,
            AreWindowsUpdatesSelected,
        }.Count(isSelected => isSelected)
        + Browsers.Sum(browser => (browser.IsCacheSelected ? 1 : 0) + (browser.SelectedSiteCount > 0 ? 1 : 0));

    private void Select(ref bool field, bool value)
    {
        if (Set(ref field, value, ""))
        {
            NotifyAll();
        }
    }
}
