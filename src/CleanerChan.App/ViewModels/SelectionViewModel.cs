using CleanerChan.App.Services;
using CleanerChan.Core.Browsers;

namespace CleanerChan.App.ViewModels;

/// <summary>The start page. It holds everything the user has selected for the next preview.</summary>
internal sealed class SelectionViewModel : ViewModel
{
    private readonly ExclusionsViewModel _exclusions;
    private bool _isTempSelected = true;
    private bool _isRecycleBinSelected;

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
        set
        {
            if (Set(ref _isTempSelected, value))
            {
                NotifyAll();
            }
        }
    }

    public bool IsRecycleBinSelected
    {
        get => _isRecycleBinSelected;
        set
        {
            if (Set(ref _isRecycleBinSelected, value))
            {
                NotifyAll();
            }
        }
    }

    public bool AreExclusionsBroken => _exclusions.IsBroken;

    public bool CanStart => !AreExclusionsBroken && SelectedCount > 0;

    public string Title => SelectedCount == 0
        ? "Nichts ausgewählt"
        : $"{Texts.Count(SelectedCount, "Bereich", "Bereiche")} ausgewählt";

    private int SelectedCount => (IsTempSelected ? 1 : 0) + (IsRecycleBinSelected ? 1 : 0)
        + Browsers.Sum(browser => (browser.IsCacheSelected ? 1 : 0) + (browser.SelectedSiteCount > 0 ? 1 : 0));
}
