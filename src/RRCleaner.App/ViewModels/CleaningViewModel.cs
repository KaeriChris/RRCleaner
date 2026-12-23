using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using RRCleaner.App.Services;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Helper;

namespace RRCleaner.App.ViewModels;

/// <summary>Deletes what the user has confirmed in the preview, then shows what is gone and what stayed.</summary>
internal sealed class CleaningViewModel : ViewModel, IDisposable
{
    private readonly IComputer _computer;
    private readonly IReadOnlyList<PreviewGroupViewModel> _groups;
    private readonly ISystemHelper? _helper;
    private readonly List<DeletedRow> _deleted = [];
    private readonly List<SkippedRow> _skipped;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _isCleaning = true;
    private bool _wasCancelled;
    private double _progress;
    private string _currentStep = "";
    private long _freedBytes;
    private int _deletedCookies;

    /// <param name="groups">The preview as the user has confirmed it.</param>
    /// <param name="staying">What the preview has already left out.</param>
    /// <param name="helper">Set if the preview needed it. It ends with the deletion.</param>
    public CleaningViewModel(
        IComputer computer,
        IReadOnlyList<PreviewGroupViewModel> groups,
        IEnumerable<StayingItem> staying,
        ISystemHelper? helper)
    {
        _helper = helper;
        _computer = computer;
        _groups = [.. groups.Where(group => group.Count > 0)];
        _skipped = [.. staying.Select(item => new SkippedRow(item.Text))];
        Start = new Command(CleanAsync);
        Cancel = new Command(() =>
        {
            _cancellation.Cancel();
            CurrentStep = "Wird beendet …";
            Notify(nameof(IsCancelling));
        });
        Close = new Command(() => Closed?.Invoke());
    }

    /// <summary>Raised when nothing more will be deleted.</summary>
    public event Action? Finished;

    /// <summary>Raised when the user has read the result.</summary>
    public event Action? Closed;

    public Command Start { get; }

    /// <summary>Takes effect before the next item.</summary>
    public Command Cancel { get; }

    public Command Close { get; }

    public bool IsCleaning
    {
        get => _isCleaning;
        private set => Set(ref _isCleaning, value);
    }

    public bool IsCancelling => _cancellation.IsCancellationRequested;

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

    public string Title => (_freedBytes, _deletedCookies, _deleted.Count) switch
    {
        ( > 0, _, _) => $"{Texts.Size(_freedBytes)} frei geworden",
        (_, > 0, _) => $"{Texts.Count(_deletedCookies, "Cookie", "Cookies")} gelöscht",
        (_, _, > 0) => "Aufgeräumt",
        _ => "Nichts gelöscht",
    };

    public string Summary => _wasCancelled
        ? "Du hast abgebrochen. Was bis dahin gelöscht war, ist weg. Alles andere steht noch."
        : "Gezählt ist nur, was wirklich gelöscht wurde.";

    public IReadOnlyList<DeletedRow> Deleted => _deleted;

    public bool HasDeleted => _deleted.Count > 0;

    public IReadOnlyList<SkippedRow> Skipped => _skipped;

    public bool HasSkipped => _skipped.Count > 0;

    public void Dispose()
    {
        _helper?.Dispose();
        _cancellation.Dispose();
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "The user must see what was deleted before the error. The error is shown too.")]
    private async Task CleanAsync()
    {
        IReadOnlyList<Exclusion>? exclusions = null;
        try
        {
            // Read again, because a second window could have changed them.
            exclusions = _computer.LoadExclusions();
        }
        catch (IOException)
        {
            _skipped.Add(new SkippedRow("Alles, weil sich deine Ausnahmen nicht lesen lassen"));
        }

        if (exclusions is not null)
        {
            var cleaners = _computer.GetCleaners().Concat(_helper?.Cleaners ?? []).ToDictionary(cleaner => cleaner.Id);
            double done = 0;
            var total = _groups.Sum(group => group.Count);
            foreach (var group in _groups)
            {
                if (IsCancelling)
                {
                    _wasCancelled = true;
                    break;
                }

                CurrentStep = $"{group.Name} …";
                try
                {
                    if (group.Cookies is { } cookies)
                    {
                        Add(group, await Task.Run(() =>
                            _computer.DeleteCookies(cookies, group.GetConfirmedSites(), exclusions)));
                    }
                    else
                    {
                        Add(group, await Task.Run(() => cleaners[group.CleanerId!].Clean(
                            group.GetConfirmedItems(), exclusions, _cancellation.Token)));
                    }
                }
                catch (Exception)
                {
                    _skipped.Add(new SkippedRow($"{group.Name}: wegen eines Fehlers beendet. Ein Teil kann schon gelöscht sein."));
                }

                done += group.Count;
                Progress = done / total;
            }
        }

        _helper?.Dispose();
        NotifyAll();
        IsCleaning = false;
        Finished?.Invoke();
    }

    private void Add(PreviewGroupViewModel group, CleaningResult result)
    {
        _wasCancelled |= result.WasCancelled;
        _freedBytes += result.FreedBytes;
        if (result.DeletedFiles + result.DeletedFolders > 0)
        {
            var files = group.CountItems(result.DeletedFiles);
            _deleted.Add(new DeletedRow(
                group.Name,
                result.DeletedFolders == 0 ? files : $"{files} und {Texts.Count(result.DeletedFolders, "Ordner", "Ordner")}",
                Texts.Size(result.FreedBytes, group.IsSizeComplete),
                group.Color));
        }

        _skipped.AddRange(SkippedRow.Create(group.CleanerId!, group.Name, result.Skipped));
    }

    private void Add(PreviewGroupViewModel group, CookieCleaningResult result)
    {
        _deletedCookies += result.DeletedCookies;
        if (result.DeletedCookies > 0)
        {
            _deleted.Add(new DeletedRow(
                group.Name,
                Texts.Count(result.DeletedSites, "Website", "Websites"),
                Texts.Count(result.DeletedCookies, "Cookie", "Cookies"),
                null));
        }

        if (result.ExcludedSites > 0)
        {
            _skipped.Add(new SkippedRow(
                $"{group.Name}: {Texts.Count(result.ExcludedSites, "Website", "Websites")}, durch deine Ausnahmen geschützt"));
        }

        if (result.Obstacle is { } obstacle)
        {
            _skipped.Add(new SkippedRow($"{group.Name}: {Texts.DescribeCookies(obstacle)}"));
        }

        if (result.MayLeaveRemnants)
        {
            _skipped.Add(new SkippedRow(
                $"{group.Name}: gelöscht, aber Reste davon können noch in der Datei des Browsers stehen"));
        }
    }
}

/// <param name="Amount">The size of files, or the number of cookies.</param>
/// <param name="Color">As in the preview, or null for cookies.</param>
internal sealed record DeletedRow(string Name, string Detail, string Amount, IBrush? Color)
{
    public bool IsCookies => Color is null;
}

/// <param name="Example">One of the items, if known.</param>
internal sealed record SkippedRow(string Text, string? Example = null)
{
    /// <summary>One row for each reason.</summary>
    public static IEnumerable<SkippedRow> Create(string id, string name, IEnumerable<SkippedItem> skipped)
    {
        foreach (var items in skipped.GroupBy(item => item.Reason).OrderBy(items => items.Key))
        {
            // The recycle bin reports a whole drive by its root.
            var isDrive = items.ToLookup(item =>
                id == PreviewGroupViewModel.RecycleBinId && item.Location is [_, ':', '\\']);
            foreach (var drive in isDrive[true])
            {
                yield return new SkippedRow(Texts.DescribeRecycleBin(drive.Location, drive.Reason));
            }

            if (isDrive[false].FirstOrDefault() is { } first)
            {
                yield return new SkippedRow(
                    $"{name}: {Texts.Describe(id, items.Key, isDrive[false].Count())}", $"z. B. {first.Location}");
            }
        }
    }
}
