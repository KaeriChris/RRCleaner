using CleanerChan.App.Services;
using CleanerChan.Core.Browsers;
using CleanerChan.Core.Cookies;

namespace CleanerChan.App.ViewModels;

/// <summary>What the user selects for one installed browser.</summary>
internal sealed class BrowserViewModel : ViewModel
{
    private readonly IComputer _computer;
    private readonly ExclusionsViewModel _exclusions;
    private bool _isCacheSelected = true;
    private bool _isActive;
    private bool _isLoading;
    private bool _isRunning;
    private Task _loading = Task.CompletedTask;
    private ProfileViewModel _profile;

    public BrowserViewModel(
        Browser browser, IReadOnlyList<BrowserProfile> profiles, IComputer computer, ExclusionsViewModel exclusions)
    {
        _computer = computer;
        _exclusions = exclusions;
        Browser = browser;
        Profiles = [.. profiles.Select(profile => new ProfileViewModel(profile, this))];
        _profile = Profiles[0];
        _profile.IsActive = true;
        Open = new Command(() => Opened?.Invoke());
        Reload = new Command(LoadAsync);
        exclusions.Changed += () =>
        {
            foreach (var profile in Profiles)
            {
                profile.UpdateSites();
            }
        };
    }

    /// <summary>Raised when the user selects or deselects something.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised when the user wants to see this browser.</summary>
    public event Action? Opened;

    public Browser Browser { get; }

    public string Name => Texts.Name(Browser);

    public string CacheTitle => $"Cache von {Name}";

    // Both versions of Opera use the same program name, so it is not known which one is running.
    public string RunningTitle => Browser is Browser.Opera or Browser.OperaGx
        ? "Opera oder Opera GX läuft noch."
        : $"{Name} läuft noch.";

    public string CacheAnalyzerId => $"browser.{Browser.ToString().ToLowerInvariant()}.cache";

    public IReadOnlyList<ProfileViewModel> Profiles { get; }

    public bool HasSeveralProfiles => Profiles.Count > 1;

    public Command Open { get; }

    public Command Reload { get; }

    public bool IsCacheSelected
    {
        get => _isCacheSelected;
        set
        {
            if (Set(ref _isCacheSelected, value))
            {
                RaiseSelectionChanged();
            }
        }
    }

    /// <summary>Whether the page for browser data shows this browser.</summary>
    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }

    public ProfileViewModel Profile
    {
        get => _profile;
        private set => Set(ref _profile, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            Set(ref _isLoading, value);
            Notify(nameof(ShowsCookies));
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            Set(ref _isRunning, value);
            Notify(nameof(ShowsCookies));
        }
    }

    public bool ShowsCookies => !IsLoading && !IsRunning;

    public int SelectedSiteCount => Profiles.Sum(profile => profile.SelectedSites.Count());

    public bool HasSelection => IsCacheSelected || SelectedSiteCount > 0;

    /// <summary>For the start page.</summary>
    public string Summary => SelectedSiteCount == 0
        ? "Cookies bleiben"
        : $"Außerdem gewählt: Cookies von {Texts.Count(SelectedSiteCount, "Website", "Websites")}";

    /// <summary>For the bar at the bottom of the page for browser data.</summary>
    public string SelectionTitle => (IsCacheSelected, SelectedSiteCount) switch
    {
        (false, 0) => $"{Name}: nichts ausgewählt",
        (true, 0) => $"{Name}: Cache",
        (false, var count) => $"{Name}: Cookies von {Texts.Count(count, "Website", "Websites")}",
        (true, var count) => $"{Name}: Cache und Cookies von {Texts.Count(count, "Website", "Websites")}",
    };

    public string SelectionHint => (IsRunning, SelectedSiteCount) switch
    {
        (true, _) => "Wird übersprungen, solange der Browser läuft.",
        (_, 0) => "Cookies bleiben alle erhalten.",
        _ => "Auf den gewählten Websites wirst du meist abgemeldet.",
    };

    public bool IsExcluded(string site) => _exclusions.CoversSite(site);

    public void Show(ProfileViewModel profile)
    {
        Profile.IsActive = false;
        profile.IsActive = true;
        Profile = profile;
    }

    /// <summary>Reads the cookies again and keeps the selection of sites that still exist.</summary>
    public Task LoadAsync() => IsLoading ? _loading : _loading = ReadAsync();

    public void RaiseSelectionChanged()
    {
        Notify(nameof(Summary));
        Notify(nameof(SelectionTitle));
        Notify(nameof(SelectionHint));
        SelectionChanged?.Invoke();
    }

    private async Task ReadAsync()
    {
        IsLoading = true;
        var (isRunning, results) = await Task.Run(() => (_computer.IsRunning(Browser), _computer.ReadCookies(Browser)));
        foreach (var profile in Profiles)
        {
            // A profile that is gone or could not be found counts as unreadable.
            var result = results.FirstOrDefault(cookies => cookies.Profile.DataFolder == profile.Profile.DataFolder)
                ?? new ProfileCookies(profile.Profile, [], Problem: CookieProblem.Unreadable);
            profile.Show(result);
        }

        IsRunning = isRunning || results.Any(cookies => cookies.Problem == CookieProblem.InUse);
        IsLoading = false;
        RaiseSelectionChanged();
    }
}
