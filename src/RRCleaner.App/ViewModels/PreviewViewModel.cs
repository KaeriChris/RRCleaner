using Avalonia.Media;
using RRCleaner.App.Services;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;

namespace RRCleaner.App.ViewModels;

/// <summary>Checks everything that is selected and shows what was found. Only <see cref="Delete"/> leads on to the deletion.</summary>
internal sealed class PreviewViewModel : ViewModel, IDisposable
{
    private static readonly IReadOnlyList<IBrush> Colors =
        [.. new[] { "#23A96A", "#E3C56A", "#075033", "#A9DFC3", "#D98A55", "#8FA63B", "#9AA5A0", "#C9A48A", "#5B8FA8" }
            .Select(Brush.Parse)];

    private readonly IComputer _computer;
    private readonly SelectionViewModel _selection;
    private readonly ExclusionsViewModel _exclusions;
    private CancellationTokenSource _cancellation = new();
    private bool _isChecking = true;
    private double _progress;
    private string _currentStep = "";

    public PreviewViewModel(IComputer computer, SelectionViewModel selection, ExclusionsViewModel exclusions)
    {
        _computer = computer;
        _selection = selection;
        _exclusions = exclusions;
        Back = new Command(() => Closed?.Invoke());
        Restart = new Command(CheckAsync);
        Delete = new Command(() =>
        {
            if (CanDelete)
            {
                Confirmed?.Invoke();
            }
        });
        exclusions.Changed += OnExclusionsChanged;
    }

    /// <summary>Raised when the user wants to leave the preview.</summary>
    public event Action? Closed;

    /// <summary>Raised when the user has agreed to delete what the preview shows.</summary>
    public event Action? Confirmed;

    /// <summary>Also cancels a running check.</summary>
    public Command Back { get; }

    public Command Restart { get; }

    public Command Delete { get; }

    public bool CanDelete => !IsChecking && (TotalCount > 0 || TotalCookies > 0);

    public IReadOnlyList<PreviewGroupViewModel> Groups { get; private set; } = [];

    /// <summary>What was selected or found, but must stay.</summary>
    public IReadOnlyList<StayingItem> Staying { get; private set; } = [];

    public bool HasStaying => Staying.Count > 0;

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (Set(ref _isChecking, value))
            {
                Notify(nameof(CanDelete));
            }
        }
    }

    /// <summary>From 0 to 1.</summary>
    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public string CurrentStep
    {
        get => _currentStep;
        private set => Set(ref _currentStep, value);
    }

    public string Title => $"{TotalText ?? "Nichts"} gefunden";

    public string Summary => TotalText ?? "Nichts zu löschen";

    public IReadOnlyList<Share> Shares =>
        [.. Groups.Where(group => group.Size > 0).Select(group => new Share(group.Size, group.Color!))];

    private long TotalSize => Groups.Sum(group => group.Size);

    private string? TotalText => (TotalCount, TotalCookies) switch
    {
        ( > 0, > 0) => $"{SizeText} und {CookieText}",
        ( > 0, _) => SizeText,
        (_, > 0) => CookieText,
        _ => null,
    };

    private string CookieText => Texts.Count(TotalCookies, "Cookie", "Cookies");

    private string SizeText
    {
        get
        {
            var text = Texts.Size(TotalSize, Groups.All(group => group.IsSizeComplete));
            return char.ToUpperInvariant(text[0]) + text[1..];
        }
    }

    private long TotalCount => Groups.Where(group => !group.IsCookies).Sum(group => group.Count);

    private long TotalCookies => Groups.Where(group => group.IsCookies).Sum(group => group.Count);

    /// <summary>Stops a running check and lets go of the exclusions.</summary>
    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
        _exclusions.Changed -= OnExclusionsChanged;
    }

    private async Task CheckAsync()
    {
        _cancellation.Dispose();
        _cancellation = new CancellationTokenSource();
        Progress = 0;
        IsChecking = true;
        try
        {
            await CheckAsync(_cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // The user has left the page.
            return;
        }

        NotifyAll();
        IsChecking = false;
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        List<PreviewGroupViewModel> groups = [];
        List<StayingItem> staying = [];
        var analyzers = _computer.GetAnalyzers().ToDictionary(analyzer => analyzer.Id);
        var browsers = _selection.Browsers.Where(browser => browser.HasSelection).ToList();
        double done = 0;
        var total = (_selection.IsTempSelected ? 1 : 0) + (_selection.IsRecycleBinSelected ? 1 : 0) + browsers.Count;

        if (_selection.IsTempSelected)
        {
            CurrentStep = "Temporäre Dateien …";
            await AnalyzeAsync(
                "user.temp",
                "Temporäre Dateien",
                "Programme legen sie bei Bedarf neu an.",
                Colors[0]);
            Progress = ++done / total;
        }

        if (_selection.IsRecycleBinSelected)
        {
            CurrentStep = "Papierkorb …";
            await AnalyzeAsync(
                PreviewGroupViewModel.RecycleBinId,
                "Papierkorb",
                "Der Inhalt ist danach endgültig weg. Windows leert ihn selbst.",
                Colors[^1]);
            Progress = ++done / total;
        }

        foreach (var browser in browsers)
        {
            CurrentStep = $"{browser.Name} …";
            await browser.LoadAsync();
            cancellationToken.ThrowIfCancellationRequested();
            if (browser.IsRunning)
            {
                staying.Add(new StayingItem($"{browser.Name}, weil der Browser noch läuft, vielleicht ohne Fenster", Restart));
                Progress = ++done / total;
                continue;
            }

            if (browser.IsCacheSelected)
            {
                await AnalyzeAsync(
                    browser.CacheAnalyzerId,
                    browser.CacheTitle,
                    "Seiten laden beim ersten Besuch etwas langsamer.",
                    Colors[1 + (int)browser.Browser]);
            }

            AddCookies(browser);
            Progress = ++done / total;
        }

        foreach (var group in groups)
        {
            group.Changed += OnTotalsChanged;
        }

        Groups = groups;
        Staying = staying;

        async Task AnalyzeAsync(string id, string name, string consequence, IBrush color)
        {
            await foreach (var result in new AnalysisRunner([analyzers[id]]).RunAsync(cancellationToken))
            {
                if (result.Error is not null)
                {
                    staying.Add(new StayingItem($"{name}, weil die Prüfung fehlgeschlagen ist"));
                    continue;
                }

                staying.AddRange(SkippedRow.Create(id, name, result.Skipped).Select(row => new StayingItem(row.Text)));
                if (result.Found.Any(item => !item.IsDirectory))
                {
                    // There can be very many files.
                    groups.Add(await Task.Run(
                        () => id == PreviewGroupViewModel.RecycleBinId
                            ? PreviewGroupViewModel.ForRecycleBin(name, consequence, color, result, _exclusions)
                            : PreviewGroupViewModel.ForFiles(name, consequence, color, result, _exclusions),
                        cancellationToken));
                }
            }
        }

        void AddCookies(BrowserViewModel browser)
        {
            var title = $"Cookies in {browser.Name}";
            foreach (var profile in browser.Profiles)
            {
                var name = browser.HasSeveralProfiles ? $"{title}, Profil „{profile.Name}“" : title;
                var sites = profile.SelectedSites.Select(site => site.Site).ToList();
                if (sites.Count > 0)
                {
                    groups.Add(PreviewGroupViewModel.ForCookies(name, profile.Cookies!, sites, _exclusions));
                }
                else if (profile.LostSelection)
                {
                    staying.Add(new StayingItem($"{name}: {profile.Problem}", Restart));
                }
            }
        }
    }

    private void OnExclusionsChanged()
    {
        foreach (var group in Groups)
        {
            group.Refresh();
        }
    }

    /// <summary>Called by the groups when the user keeps or takes back an item.</summary>
    private void OnTotalsChanged()
    {
        Notify(nameof(Title));
        Notify(nameof(Summary));
        Notify(nameof(Shares));
        Notify(nameof(CanDelete));
    }
}

/// <param name="Retry">Set if the user can do something about it and check again.</param>
internal sealed record StayingItem(string Text, Command? Retry = null);

/// <summary>One part of the bar that compares sizes.</summary>
internal sealed record Share(long Size, IBrush Brush);
