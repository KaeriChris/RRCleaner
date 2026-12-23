using CleanerChan.App.Services;
using CleanerChan.Core.Exclusions;
using CleanerChan.Core.Recycling;

namespace CleanerChan.App.ViewModels;

/// <summary>The exclusion list. All other pages ask it what must stay.</summary>
internal sealed class ExclusionsViewModel : ViewModel
{
    private readonly IComputer _computer;
    private List<Exclusion> _exclusions = [];
    private int _kindIndex;
    private string _input = "";
    private string? _error;

    public ExclusionsViewModel(IComputer computer)
    {
        _computer = computer;
        Add = new Command(AddInput);
        StartOver = new Command(() => Save([]));
        try
        {
            _exclusions = [.. computer.LoadExclusions()];
        }
        catch (IOException)
        {
            IsBroken = true;
        }
    }

    /// <summary>Raised after every change of the list.</summary>
    public event Action? Changed;

    public Command Add { get; }

    public Command StartOver { get; }

    /// <summary>The saved list cannot be read. Nothing may be checked until the user has decided what to do.</summary>
    public bool IsBroken { get; private set; }

    public bool IsUsable => !IsBroken;

    public bool IsEmpty => IsUsable && _exclusions.Count == 0;

    public string Badge => _exclusions.Count == 0 ? "" : _exclusions.Count.ToString(provider: null);

    public IReadOnlyList<ExclusionRow> Rows =>
    [
        .. _exclusions.Select(exclusion => new ExclusionRow(
            exclusion.Kind switch
            {
                ExclusionKind.Folder => "Ordner",
                ExclusionKind.File => "Datei",
                _ => "Website",
            },
            exclusion.Kind == ExclusionKind.Site ? Texts.Site(exclusion.Value) : exclusion.Value,
            new Command(() => Save(_exclusions.Where(other => other != exclusion))))),
    ];

    /// <summary>Index of the <see cref="ExclusionKind"/> for the next entry.</summary>
    public int KindIndex
    {
        get => _kindIndex;
        set
        {
            if (Set(ref _kindIndex, value))
            {
                Error = null;
                Notify(nameof(InputLabel));
                Notify(nameof(InputHint));
                Notify(nameof(CanBrowse));
            }
        }
    }

    public ExclusionKind Kind => (ExclusionKind)Math.Max(KindIndex, 0);

    public string InputLabel => Kind switch
    {
        ExclusionKind.Folder => "Pfad des Ordners",
        ExclusionKind.File => "Pfad der Datei",
        _ => "Adresse der Website",
    };

    public string InputHint => Kind switch
    {
        ExclusionKind.Folder => @"z. B. D:\Projekte",
        ExclusionKind.File => @"z. B. D:\Projekte\notiz.txt",
        _ => "z. B. beispiel.de",
    };

    public bool CanBrowse => Kind != ExclusionKind.Site;

    public string Input
    {
        get => _input;
        set
        {
            if (Set(ref _input, value))
            {
                Error = null;
            }
        }
    }

    public string? Error
    {
        get => _error;
        private set => Set(ref _error, value);
    }

    public bool CoversPath(string path) => _exclusions.Exists(exclusion => exclusion.CoversPath(path));

    public bool Covers(RecycledItem item) => _exclusions.Exists(item.IsCoveredBy);

    public bool CoversSite(string site) => _exclusions.Exists(exclusion => exclusion.CoversSite(site));

    public void Keep(Exclusion exclusion)
    {
        if (!_exclusions.Contains(exclusion))
        {
            Save(_exclusions.Append(exclusion));
        }
    }

    private void AddInput()
    {
        if (Exclusion.TryCreate(Kind, Input) is not { } exclusion)
        {
            Error = Kind == ExclusionKind.Site
                ? "Das ist keine vollständige Adresse. Beispiel: beispiel.de"
                : @"Das ist kein vollständiger Pfad auf einem Laufwerk dieses PCs. Beispiel: D:\Projekte";
            return;
        }

        Input = "";
        Keep(exclusion);
    }

    private void Save(IEnumerable<Exclusion> exclusions)
    {
        List<Exclusion> changed = [.. exclusions];
        try
        {
            _computer.SaveExclusions(changed);
        }
        catch (IOException)
        {
            Error = "Die Ausnahmen konnten nicht gespeichert werden. Es bleibt bei der bisherigen Liste.";
            return;
        }

        _exclusions = changed;
        IsBroken = false;
        Error = null;
        NotifyAll();
        Changed?.Invoke();
    }
}

internal sealed record ExclusionRow(string Kind, string Value, Command Remove);
