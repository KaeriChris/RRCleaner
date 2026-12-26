using RRCleaner.App.Services;
using RRCleaner.Core.Backups;
using RRCleaner.Core.Browsers;

namespace RRCleaner.App.ViewModels;

/// <summary>The page that saves all data of a browser in a file and brings it back.</summary>
internal sealed class BackupsViewModel : ViewModel
{
    private readonly IComputer _computer;
    private CancellationTokenSource? _cancellation;
    private string? _chosenPath;
    private BackupInfo? _chosen;
    private double _progress;
    private string _currentStep = "";
    private bool _canCancel;

    public BackupsViewModel(IComputer computer, SelectionViewModel selection)
    {
        _computer = computer;
        Rows = [.. selection.Browsers.Select(browser => new BackupRow(browser.Browser))];
        foreach (var row in Rows)
        {
            row.PropertyChanged += (_, _) => Notify(nameof(CanSave));
        }

        Cancel = new Command(() =>
        {
            if (CanCancel)
            {
                CanCancel = false;
                CurrentStep = "Wird beendet …";
                _cancellation?.Cancel();
            }
        });
        Restore = new Command(RestoreAsync);
        Discard = new Command(() => Choose(null, null));
    }

    public event Action? Started;

    /// <summary>Raised when nothing more will be changed.</summary>
    public event Action? Finished;

    /// <summary>The installed browsers.</summary>
    public IReadOnlyList<BackupRow> Rows { get; }

    public bool HasBrowsers => Rows.Count > 0;

    public bool CanSave => Rows.Any(row => row.IsSelected);

    public Command Cancel { get; }

    public Command Restore { get; }

    public Command Discard { get; }

    public bool IsWorking => _cancellation is not null;

    /// <summary>False if the current step has to be finished.</summary>
    public bool CanCancel
    {
        get => _canCancel;
        private set => Set(ref _canCancel, value);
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

    /// <summary>What happened last.</summary>
    public IReadOnlyList<BackupMessage> Messages { get; private set; } = [];

    public bool HasMessages => Messages.Count > 0;

    /// <summary>A backup is open and waits for a confirmation.</summary>
    public bool HasChosen => _chosen is not null;

    public string ChosenTitle => _chosen is null ? "" : $"{Texts.Name(_chosen.Browser)} wiederherstellen?";

    public string ChosenDetail => _chosen is null
        ? ""
        : $"Gesichert am {Texts.Time(_chosen.CreatedAt)}, {Texts.Size(_chosen.SizeInBytes)}. "
            + $"Alles in {Texts.Name(_chosen.Browser)} wird auf diesen Stand gesetzt, in allen Profilen. "
            + "Der jetzige Stand bleibt daneben liegen, bis du ihn löschst.";

    /// <summary>States from before a restoration.</summary>
    public IReadOnlyList<BackupRemainsRow> Remains { get; private set; } = [];

    public bool HasRemains => Remains.Count > 0;

    /// <summary>Looks again for what earlier restorations have left. Also finds browsers without data.</summary>
    public void Refresh()
    {
        Remains =
        [
            .. from browser in Enum.GetValues<Browser>()
               let found = _computer.FindBackupRemains(browser)
               where found.HasPrevious || found.HasRemnant
               select new BackupRemainsRow(browser, found, this),
        ];
        Notify(nameof(Remains));
        Notify(nameof(HasRemains));
    }

    /// <summary>Saves the selected browsers, one file each.</summary>
    public Task SaveAsync(string folder) => WorkAsync(async (progress, cancellationToken) =>
    {
        var messages = new List<BackupMessage>();
        foreach (var row in Rows.Where(row => row.IsSelected).ToList())
        {
            CanCancel = true;
            Progress = 0;
            CurrentStep = $"{row.Name} wird gesichert und die Sicherung geprüft.";
            var result = await Task.Run(() => _computer.CreateBackup(row.Browser, folder, progress, cancellationToken));
            messages.Add(result.Path is null
                ? new BackupMessage($"{row.Name} wurde nicht gesichert", Texts.Describe(result.Problem!.Value))
                : new BackupMessage(
                    $"{row.Name} ist gesichert",
                    result.Path,
                    result.MayMissProfiles
                        ? "Mindestens ein Firefox-Profil kann außerhalb des üblichen Ordners liegen. Es ist dann nicht in der Sicherung."
                        : null));
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }

        return messages;
    });

    /// <summary>Shows what is in a file. Nothing is restored yet.</summary>
    public async Task OpenAsync(string path)
    {
        BackupProblem? problem = null;
        var info = await Task.Run(() => _computer.ReadBackup(path, out problem));
        Choose(path, info);
        Show(info is null ? [new BackupMessage("Diese Datei lässt sich nicht verwenden", Texts.Describe(problem!.Value))] : []);
    }

    public Task RestoreAsync()
    {
        if (_chosen is not { } info || _chosenPath is not { } path)
        {
            return Task.CompletedTask;
        }

        var name = Texts.Name(info.Browser);
        return WorkAsync(async (progress, cancellationToken) =>
        {
            CanCancel = true;
            CurrentStep = $"Die Sicherung von {name} wird entpackt und geprüft. Starte {name} jetzt nicht.";
            var problem = await Task.Run(() => _computer.RestoreBackup(path, info, progress, cancellationToken));
            if (problem is null)
            {
                Choose(null, null);
            }

            return
            [
                problem is null
                    ? new BackupMessage(
                        $"{name} ist wiederhergestellt",
                        $"Starte {name} und prüfe, ob alles stimmt. Danach kannst du den vorherigen Stand unten löschen.")
                    : new BackupMessage($"{name} wurde nicht wiederhergestellt", Texts.Describe(problem.Value)),
            ];
        });
    }

    public Task UndoAsync(Browser browser) => WorkAsync(async (_, _) =>
    {
        var name = Texts.Name(browser);
        CurrentStep = $"Der vorherige Stand von {name} kommt zurück. Starte {name} jetzt nicht.";
        var problem = await Task.Run(() => _computer.UndoRestore(browser));
        return
        [
            problem is null
                ? new BackupMessage($"{name} ist wieder auf dem vorherigen Stand", "Die Sicherungsdatei gibt es weiterhin.")
                : new BackupMessage($"Der vorherige Stand von {name} ist nicht zurück", Texts.Describe(problem.Value)),
        ];
    });

    public Task RemoveAsync(Browser browser) => WorkAsync(async (_, _) =>
    {
        var name = Texts.Name(browser);
        CurrentStep = $"Der vorherige Stand von {name} wird gelöscht.";
        BackupProblem? problem;
        try
        {
            var exclusions = _computer.LoadExclusions();
            problem = await Task.Run(() => _computer.RemoveBackupRemains(browser, exclusions));
        }
        catch (IOException)
        {
            return [new BackupMessage("Nichts gelöscht", "Deine Ausnahmen lassen sich nicht lesen.")];
        }

        return
        [
            problem is null
                ? new BackupMessage($"Der vorherige Stand von {name} ist gelöscht", $"Der jetzige Stand von {name} ist unverändert.")
                : new BackupMessage($"Der vorherige Stand von {name} ist nicht ganz gelöscht", Texts.Describe(problem.Value)),
        ];
    });

    private async Task WorkAsync(Func<IProgress<double>, CancellationToken, Task<IReadOnlyList<BackupMessage>>> work)
    {
        if (IsWorking)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        Progress = 0;
        Show([]);
        Notify(nameof(IsWorking));
        Started?.Invoke();
        IReadOnlyList<BackupMessage> messages = [];
        try
        {
            messages = await work(new Progress<double>(value => Progress = value), cancellation.Token);
        }
        finally
        {
            _cancellation = null;
            CanCancel = false;
            Refresh();
            Show(messages);
            Notify(nameof(IsWorking));
            Finished?.Invoke();
        }
    }

    private void Choose(string? path, BackupInfo? info)
    {
        _chosenPath = path;
        _chosen = info;
        Notify(nameof(HasChosen));
        Notify(nameof(ChosenTitle));
        Notify(nameof(ChosenDetail));
    }

    private void Show(IReadOnlyList<BackupMessage> messages)
    {
        Messages = messages;
        Notify(nameof(Messages));
        Notify(nameof(HasMessages));
    }
}

/// <summary>An installed browser that can be saved.</summary>
internal sealed class BackupRow(Browser browser) : ViewModel
{
    private bool _isSelected;

    public Browser Browser => browser;

    public string Name => Texts.Name(browser);

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }
}

/// <param name="Hint">Something the user should know in addition, or null.</param>
internal sealed record BackupMessage(string Title, string Text, string? Hint = null);

/// <summary>What a restoration has left next to the data of a browser.</summary>
internal sealed class BackupRemainsRow : ViewModel
{
    private readonly BackupRemains _remains;
    private bool _isAsking;

    public BackupRemainsRow(Browser browser, BackupRemains remains, BackupsViewModel page)
    {
        _remains = remains;
        Name = Texts.Name(browser);
        Undo = new Command(() => page.UndoAsync(browser));
        AskRemove = new Command(() => IsAsking = true);
        Keep = new Command(() => IsAsking = false);
        Remove = new Command(() => page.RemoveAsync(browser));
    }

    public string Name { get; }

    public string Text => (_remains.HasPrevious, _remains.IsInterrupted) switch
    {
        (true, false) => "So war der Browser vor der Wiederherstellung, samt Logins. Kommt dieser Stand zurück, ist alles weg, was seitdem im Browser dazukam.",
        (true, true) => "Die Wiederherstellung wurde unterbrochen. Deine Browserdaten liegen nur noch hier. Lass den Browser geschlossen und hole sie zurück. Was er seit der Unterbrechung neu angelegt hat, geht dabei verloren.",
        _ => "Hier liegt ein unfertiger Rest einer Wiederherstellung. Er wird nicht mehr gebraucht.",
    };

    public bool CanUndo => _remains.HasPrevious && !IsAsking;

    public bool CanRemove => !_remains.IsInterrupted && !IsAsking;

    /// <summary>The user has to confirm the deletion.</summary>
    public bool IsAsking
    {
        get => _isAsking;
        private set
        {
            Set(ref _isAsking, value);
            Notify(nameof(CanUndo));
            Notify(nameof(CanRemove));
        }
    }

    public Command Undo { get; }

    public Command AskRemove { get; }

    public Command Keep { get; }

    public Command Remove { get; }
}
