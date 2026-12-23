using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Updates;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Analysis;

/// <summary>Lists the content of target folders, but never the target folders themselves.</summary>
internal sealed class FolderAnalyzer(FolderTarget target, Lazy<TargetRules> rules, TimeProvider? time = null) : IAnalyzer
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string Id => target.Id;

    public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken)
    {
        var entries = new List<AnalysisEntry>();
        var places = target.GetPlaces().ToList();
        if (target.FindObstacle is { } findObstacle
            && places.Find(place => Path.Exists(place.Path)) is { } first
            && UpdateWatch.Ask(findObstacle, UpdateWatch.FirstLimit, cancellationToken) is { } obstacle)
        {
            return [new SkippedItem(first.Path, obstacle)];
        }

        foreach (var place in places)
        {
            if (place.OnlyFile is null)
            {
                AnalyzeFolder(place, entries, cancellationToken);
            }
            else
            {
                AnalyzeFile(place, entries);
            }
        }

        return entries;
    }

    private void AnalyzeFile(TargetPlace place, List<AnalysisEntry> entries)
    {
        if (!File.Exists(place.Path))
        {
            return;
        }

        using var opened = TargetFolder.Open(place, rules.Value, out var obstacle);
        if (opened is null)
        {
            entries.Add(obstacle!);
            return;
        }

        try
        {
            // From the list of the folder, because the file itself may be in use.
            var file = opened.Folder.List().Find(entry =>
                !entry.IsDirectory && string.Equals(entry.Name, place.OnlyFile, StringComparison.OrdinalIgnoreCase));
            if (file is not null)
            {
                var obstacleToFile = opened.RestartList.Covers(place.Path)
                    ? SkipReason.NeededForRestart
                    : rules.Value.CheckItem(place.Path, file, target.MinimumAge, _time.GetUtcNow().ToFileTime());
                entries.Add(obstacleToFile is { } reason
                    ? new SkippedItem(place.Path, reason)
                    : new FoundItem(place.Path, file.Size, IsDirectory: false, file.Version));
            }
        }
        catch (IOException)
        {
            entries.Add(new SkippedItem(place.Path, SkipReason.Unreadable));
        }
    }

    private void AnalyzeFolder(TargetPlace place, List<AnalysisEntry> entries, CancellationToken cancellationToken)
    {
        var targetFolder = place.Folder;
        if (!Directory.Exists(targetFolder))
        {
            return;
        }

        RestartList restartList;
        using (var opened = TargetFolder.Open(place, rules.Value, out var obstacle))
        {
            if (opened is null)
            {
                entries.Add(obstacle!);
                return;
            }

            restartList = opened.RestartList;
        }

        var now = _time.GetUtcNow().ToFileTime();
        var start = entries.Count;

        // The list grows while it is worked through. That avoids recursion, which a deeply nested folder could
        // use to overflow the stack.
        var folders = new List<Folder> { new(targetFolder, Parent: null) };
        for (var i = 0; i < folders.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = folders[i];

            List<DirectoryEntry> children;
            try
            {
                children = DirectoryReader.Read(folder.Path, out var current);

                // Windows is late in updating the times in the list of the parent folder.
                folder.Version = current.Version;
                folder.Reason = rules.Value.CheckItem(folder.Path, current, target.MinimumAge, now)
                    ?? (restartList.NeedsFolder(folder.Path) ? SkipReason.NeededForRestart : null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Skip(folder, folder.Path, SkipReason.Unreadable);
                continue;
            }

            foreach (var child in children)
            {
                var path = Path.Join(folder.Path, child.Name);
                if (restartList.Covers(path))
                {
                    Skip(folder, path, SkipReason.NeededForRestart);
                    continue;
                }

                var reason = rules.Value.CheckItem(path, child, target.MinimumAge, now);
                if (child.IsDirectory && reason is not (SkipReason.Redirected or SkipReason.Protected))
                {
                    // Even if the folder itself has to stay, its content may go.
                    folders.Add(new Folder(path, folder));
                }
                else if (reason is not null)
                {
                    Skip(folder, path, reason.Value);
                }
                else
                {
                    entries.Add(new FoundItem(path, child.Size, IsDirectory: false, child.Version));
                }
            }
        }

        // Backwards, so that each folder comes after its subfolders. Index 0 is the target itself, which stays.
        for (var i = folders.Count - 1; i > 0; i--)
        {
            var folder = folders[i];
            if (target.IsCollection(targetFolder, folder.Path))
            {
                continue;
            }

            if (folder.MustStay)
            {
                folder.Parent!.MustStay = true;
            }
            else if (folder.Reason is { } reason)
            {
                Skip(folder.Parent!, folder.Path, reason);
            }
            else
            {
                entries.Add(new FoundItem(folder.Path, 0, IsDirectory: true, folder.Version));
            }
        }

        // C8: if something in an entry stays, all of it does.
        var staying = entries.Skip(start).OfType<SkippedItem>()
            .Select(item => target.FindWhole(targetFolder, item.Location)).OfType<string>().ToHashSet();
        for (var i = start; staying.Count > 0 && i < entries.Count; i++)
        {
            if (entries[i] is FoundItem item && target.FindWhole(targetFolder, item.Location) is { } whole
                && staying.Contains(whole))
            {
                entries[i] = new SkippedItem(item.Location, SkipReason.PartOfUpdate);
            }
        }

        void Skip(Folder container, string path, SkipReason reason)
        {
            entries.Add(new SkippedItem(path, reason));
            container.MustStay = true;
        }
    }

    private sealed record Folder(string Path, Folder? Parent)
    {
        public ItemVersion Version { get; set; }

        /// <summary>Why the folder itself has to stay.</summary>
        public SkipReason? Reason { get; set; }

        public bool MustStay { get; set; }
    }
}
