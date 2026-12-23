using Avalonia.Media;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cookies;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Recycling;

namespace RRCleaner.App.ViewModels;

/// <summary>Everything found by one check, such as all temporary files.</summary>
internal sealed class PreviewGroupViewModel : ViewModel
{
    public const string RecycleBinId = "user.recyclebin";

    private readonly IReadOnlyList<FoundItem> _folders;
    private readonly string? _note;
    private bool _isOpen;

    private PreviewGroupViewModel(
        string? cleanerId,
        string name,
        string consequence,
        IEnumerable<PreviewItemViewModel> items,
        IReadOnlyList<FoundItem> folders,
        IBrush? color,
        string? note = null,
        ProfileCookies? cookies = null)
    {
        CleanerId = cleanerId;
        Name = name;
        Consequence = consequence;
        Color = color;
        _folders = folders;
        _note = note;
        Cookies = cookies;
        Items = [.. items];
        foreach (var item in Items)
        {
            item.SelectionChanged += OnSelectionChanged;
        }

        CountSelected();
    }

    /// <summary>Raised when the totals have changed.</summary>
    public event Action? Changed;

    /// <summary>The cleaner that can delete the items, or null for cookies.</summary>
    public string? CleanerId { get; }

    public string Name { get; }

    public string Consequence { get; }

    /// <summary>The colour in the bar, or null for cookies, whose size is unknown.</summary>
    public IBrush? Color { get; }

    /// <summary>All cookies of the profile as the user has seen them, or null for files.</summary>
    public ProfileCookies? Cookies { get; }

    public bool IsCookies => Cookies is not null;

    public IReadOnlyList<PreviewItemViewModel> Items { get; }

    /// <summary>Size of all files that the user has not taken out.</summary>
    public long Size { get; private set; }

    /// <summary>False if the size of something in <see cref="Size"/> is unknown.</summary>
    public bool IsSizeComplete { get; private set; } = true;

    /// <summary>Number of files or cookies that the user has not taken out.</summary>
    public long Count { get; private set; }

    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    public string MainText => IsCookies ? Texts.Count(Count, "Cookie", "Cookies") : Texts.Size(Size, IsSizeComplete);

    public string SideText => IsCookies
        ? Texts.Count(Items.Count(item => item.IsSelected), "Website", "Websites")
        : CountItems(Count);

    public string? Note => _folders.Count == 0
        ? _note
        : $"{_note} Dazu {Texts.Count(_folders.Count, "Ordner", "Ordner")}. Ein Ordner kommt nur weg, wenn er danach leer ist.".TrimStart();

    public string CountItems(long count) => CleanerId == RecycleBinId
        ? Texts.Count(count, "Eintrag", "Einträge")
        : Texts.Count(count, "Datei", "Dateien");

    /// <summary>Everything that the user has not taken out.</summary>
    public IReadOnlyList<FoundItem> GetConfirmedItems() =>
        [.. Items.Where(item => item.IsSelected).Select(item => item.Source).OfType<FoundItem>(), .. _folders];

    /// <summary>The names of all sites that the user has not taken out.</summary>
    public IReadOnlyList<string> GetConfirmedSites() =>
        [.. Items.Where(item => item.IsSelected).Select(item => item.Site).OfType<string>()];

    public static PreviewGroupViewModel ForFiles(
        string name, string consequence, IBrush color, AnalysisResult result, ExclusionsViewModel exclusions) =>
        new(
            result.AnalyzerId,
            name,
            consequence,
            result.Found.Where(item => !item.IsDirectory).OrderByDescending(file => file.SizeInBytes).Select(file => new PreviewItemViewModel(
                file.Location,
                Texts.Size(file.SizeInBytes),
                file.SizeInBytes,
                1,
                () => exclusions.CoversPath(file.Location),
                () => exclusions.Keep(Exclusion.ForFile(file.Location)),
                file)),
            [.. result.Found.Where(item => item.IsDirectory)],
            color);

    /// <summary>The helper takes no paths, so an exclusion keeps everything that it has found for this target.</summary>
    public static PreviewGroupViewModel ForWindows(
        string name, string consequence, IBrush color, AnalysisResult result, ExclusionsViewModel exclusions)
    {
        var isExcluded = result.Found.Any(item => exclusions.CoversPath(item.Location));
        return new PreviewGroupViewModel(
            result.AnalyzerId,
            name,
            consequence,
            result.Found.Where(item => !item.IsDirectory).OrderByDescending(file => file.SizeInBytes).Select(file => new PreviewItemViewModel(
                file.Location, Texts.Size(file.SizeInBytes), file.SizeInBytes, 1, () => isExcluded, null, file)),
            [.. result.Found.Where(item => item.IsDirectory)],
            color,
            "Dieser Bereich geht nur im Ganzen. Willst du etwas davon behalten, lass ihn in der Auswahl weg. Trifft eine Ausnahme etwas darin, bleibt alles stehen.");
    }

    /// <summary>Windows can only empty the bin of a whole drive, so an exclusion keeps all items there.</summary>
    public static PreviewGroupViewModel ForRecycleBin(
        string name, string consequence, IBrush color, AnalysisResult result, ExclusionsViewModel exclusions)
    {
        var drives = result.Found.OfType<RecycledItem>().GroupBy(item => item.Drive).Select(drive => drive.ToList());
        return new PreviewGroupViewModel(
            result.AnalyzerId,
            name,
            consequence,
            from drive in drives
            let isExcluded = drive.Exists(exclusions.Covers)
            from item in drive
            orderby item.SizeInBytes descending
            select new PreviewItemViewModel(
                item.Location,
                (item.IsFolder ? "Ordner samt Inhalt, " : "") + (item.IsSizeKnown ? Texts.Size(item.SizeInBytes) : "Größe unbekannt"),
                item.SizeInBytes,
                1, () => isExcluded, null, item),
            [],
            color,
            "Windows leert den Papierkorb eines Laufwerks nur im Ganzen. Willst du etwas behalten, stelle es vorher wieder her.");
    }

    public static PreviewGroupViewModel ForCookies(
        string name, ProfileCookies cookies, IEnumerable<CookieSite> sites, ExclusionsViewModel exclusions) => new(
            null,
            name,
            "Du wirst dort meist abgemeldet, bei Anmeldediensten auch auf anderen Websites. Andere gespeicherte Daten der Websites bleiben.",
            sites.Select(site => new PreviewItemViewModel(
                Texts.Site(site.Name),
                Texts.Count(site.CookieCount, "Cookie", "Cookies"),
                0,
                site.CookieCount,
                () => exclusions.CoversSite(site.Name),
                () => exclusions.Keep(Exclusion.ForSite(site.Name)))
            {
                Site = site.Name,
            }),
            [],
            null,
            cookies: cookies);

    /// <summary>Checks all items against the exclusions again.</summary>
    public void Refresh()
    {
        foreach (var item in Items)
        {
            item.Refresh();
        }

        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        CountSelected();
        Notify(nameof(MainText));
        Notify(nameof(SideText));
        Changed?.Invoke();
    }

    private void CountSelected()
    {
        (Size, Count, IsSizeComplete) = (0, 0, true);
        foreach (var item in Items.Where(item => item.IsSelected))
        {
            Size += item.Size;
            Count += item.Count;
            IsSizeComplete &= item.Source is not RecycledItem { IsSizeKnown: false };
        }
    }
}

/// <summary>A file, an entry of the recycle bin, or the cookies of one site.</summary>
internal sealed class PreviewItemViewModel : ViewModel
{
    private readonly Func<bool> _isExcluded;
    private readonly Action? _keepAlways;
    private bool _isTakenOut;

    /// <param name="keepAlways">Null if the user cannot take out this item alone.</param>
    public PreviewItemViewModel(
        string name,
        string detail,
        long size,
        long count,
        Func<bool> isExcluded,
        Action? keepAlways,
        FoundItem? source = null)
    {
        Source = source;
        _isExcluded = isExcluded;
        _keepAlways = keepAlways;
        Name = name;
        Detail = detail;
        Size = size;
        Count = count;
        IsExcluded = isExcluded();
    }

    /// <summary>Raised when the user has taken out or taken back this item.</summary>
    public event Action? SelectionChanged;

    public string Name { get; }

    public string Detail { get; }

    public long Size { get; }

    public long Count { get; }

    public FoundItem? Source { get; }

    /// <summary>The <see cref="CookieSite.Name"/>, or null for a file.</summary>
    public string? Site { get; init; }

    // Created on demand, because there can be very many items.
    public Command? KeepAlways => _keepAlways is null ? null : new Command(_keepAlways);

    public string KeepText => (IsExcluded, _keepAlways) switch
    {
        (true, null) => "Bleibt",
        (true, _) => "Ausnahme",
        (_, null) => "",
        _ => "Immer behalten",
    };

    public bool IsExcluded { get; private set; }

    public bool CanSelect => !IsExcluded && _keepAlways is not null;

    public bool IsSelected
    {
        get => !_isTakenOut && !IsExcluded;
        set
        {
            if (Set(ref _isTakenOut, !value))
            {
                SelectionChanged?.Invoke();
            }
        }
    }

    public void Refresh()
    {
        var isExcluded = _isExcluded();
        if (isExcluded != IsExcluded)
        {
            IsExcluded = isExcluded;
            NotifyAll();
        }
    }
}
