using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cookies;

namespace RRCleaner.App.ViewModels;

/// <summary>The cookies of one browser profile, grouped by site.</summary>
internal sealed class ProfileViewModel(BrowserProfile profile, BrowserViewModel browser) : ViewModel
{
    private List<SiteViewModel> _sites = [];
    private bool _isActive;
    private string _search = "";

    public BrowserProfile Profile => profile;

    public string Name => profile.Name;

    public Command Activate => new(() => browser.Show(this));

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }

    public string? Problem { get; private set; }

    /// <summary>What <see cref="Show"/> got last.</summary>
    public ProfileCookies? Cookies { get; private set; }

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                NotifyAll();
            }
        }
    }

    public bool ShowsSites => Problem is null;

    public IReadOnlyList<SiteViewModel> VisibleSites => Problem is not null
        ? []
        : [.. _sites.Where(site => site.Name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase))];

    public string? EmptyText => Problem is not null || VisibleSites.Count > 0
        ? null
        : _sites.Count == 0 ? "In diesem Profil gibt es keine Cookies." : "Keine Website gefunden.";

    public IEnumerable<SiteViewModel> SelectedSites =>
        Problem is null ? _sites.Where(site => site.IsSelected) : [];

    /// <summary>The user has selected sites here, but they cannot be read any more.</summary>
    public bool LostSelection => Problem is not null && _sites.Exists(site => site.IsSelected);

    public string SelectAllText => Search.Trim().Length == 0 ? "Alle auswählen" : "Alle Treffer auswählen";

    public bool CanSelectAll => VisibleSites.Any(site => !site.IsExcluded);

    /// <summary>Selects or deselects all visible sites.</summary>
    public bool AreAllSelected
    {
        get => CanSelectAll && VisibleSites.All(site => site.IsSelected || site.IsExcluded);
        set
        {
            foreach (var site in VisibleSites.Where(site => !site.IsExcluded))
            {
                site.SetSelected(value);
            }

            OnSelectionChanged();
        }
    }

    public void Show(ProfileCookies cookies)
    {
        Cookies = cookies;
        Problem = cookies.Problem switch
        {
            null or CookieProblem.InUse => null,
            CookieProblem.NotShutDownCleanly =>
                $"{browser.Name} wurde nicht richtig beendet. Starte den Browser einmal und schließe ihn wieder.",
            CookieProblem.Redirected =>
                "Die Cookies liegen hinter einer Umleitung in einen anderen Ordner. Der folgt RRCleaner aus Sicherheitsgründen nicht.",
            _ => "Die Cookies lassen sich nicht lesen.",
        };

        // After a problem the sites are unknown but not gone, so the selection waits for the next try.
        if (cookies.Problem is null)
        {
            var selected = _sites.Where(site => site.IsSelected).Select(site => site.Site.Name).ToHashSet(StringComparer.Ordinal);
            _sites = [.. cookies.Sites.Select(site => new SiteViewModel(site, this, selected.Contains(site.Name)))];
        }

        NotifyAll();
    }

    public void UpdateSites()
    {
        foreach (var site in _sites)
        {
            site.Refresh();
        }

        OnSelectionChanged();
    }

    public void OnSelectionChanged()
    {
        Notify(nameof(AreAllSelected));
        Notify(nameof(CanSelectAll));
        browser.RaiseSelectionChanged();
    }

    public bool IsExcluded(string site) => browser.IsExcluded(site);
}

internal sealed class SiteViewModel(CookieSite site, ProfileViewModel profile, bool isSelected) : ViewModel
{
    private bool _isSelected = isSelected;

    public CookieSite Site => site;

    public string Name { get; } = Texts.Site(site.Name);

    public string Count { get; } = Texts.Count(site.CookieCount, "Cookie", "Cookies");

    public bool IsExcluded => profile.IsExcluded(site.Name);

    public bool CanSelect => !IsExcluded;

    public bool IsSelected
    {
        get => _isSelected && !IsExcluded;
        set
        {
            SetSelected(value);
            profile.OnSelectionChanged();
        }
    }

    public void SetSelected(bool value) => Set(ref _isSelected, value, nameof(IsSelected));

    public void Refresh() => NotifyAll();
}
