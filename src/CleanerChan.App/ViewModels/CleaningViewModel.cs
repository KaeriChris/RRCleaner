using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using CleanerChan.App.Services;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Exclusions;

namespace CleanerChan.App.ViewModels;

/// <summary>Deletes what the user has confirmed in the preview, then shows what is gone and what stayed.</summary>
internal sealed class CleaningViewModel : ViewModel, IDisposable
{
    private readonly IComputer _computer;
    private readonly IReadOnlyList<PreviewGroupViewModel> _groups;
    private readonly List<DeletedRow> _deleted = [];
    private readonly List<SkippedRow> _skipped;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _isCleaning = true;
    private bool _wasCancelled;
    private double _progress;
    private string _currentStep = "";
    private long _freedBytes;

    /// <param name="groups">The preview as the user has confirmed it.</param>
    /// <param name="staying">What the preview has already left out.</param>
    public CleaningViewModel(
        IComputer computer, IReadOnlyList<PreviewGroupViewModel> groups, IEnumerable<StayingItem> staying)
    {
        _computer = computer;
        _groups = [.. groups.Where(group => group is { CleanerId: not null, Count: > 0 })];
        _skipped = [.. staying.Select(item => new SkippedRow(item.Text))];
        _skipped.AddRange(groups.Where(group => group is { IsCookies: true, Count: > 0 })
            .Select(group => new SkippedRow($"{group.Name}: Diese Version löscht noch keine Cookies")));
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

    public string Title => (_freedBytes, _deleted.Count) switch
    {
        ( > 0, _) => $"{Texts.Size(_freedBytes)} frei geworden",
        (_, > 0) => "Aufgeräumt",
        _ => "Nichts gelöscht",
    };

    public string Summary => _wasCancelled
        ? "Du hast abgebrochen. Was bis dahin gelöscht war, ist weg. Alles andere steht noch."
        : "Gezählt ist nur, was wirklich gelöscht wurde.";

    public IReadOnlyList<DeletedRow> Deleted => _deleted;

    public bool HasDeleted => _deleted.Count > 0;

    public IReadOnlyList<SkippedRow> Skipped => _skipped;

    public bool HasSkipped => _skipped.Count > 0;

    public void Dispose() => _cancellation.Dispose();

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
            var cleaners = _computer.GetCleaners().ToDictionary(cleaner => cleaner.Id);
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
                    Add(group, await Task.Run(() => cleaners[group.CleanerId!].Clean(
                        group.GetConfirmedItems(), exclusions, _cancellation.Token)));
                }
                catch (Exception)
                {
                    _skipped.Add(new SkippedRow($"{group.Name}: wegen eines Fehlers beendet. Ein Teil kann schon gelöscht sein."));
                }

                done += group.Count;
                Progress = done / total;
            }
        }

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
                group.Color!));
        }

        _skipped.AddRange(SkippedRow.Create(group.CleanerId!, group.Name, result.Skipped));
    }
}

internal sealed record DeletedRow(string Name, string Detail, string Size, IBrush Color);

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
                    $"{name}: {Texts.Describe(items.Key, isDrive[false].Count())}", $"z. B. {first.Location}");
            }
        }
    }
}
