using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Analysis;

/// <summary>Lists the content of target folders, but never the target folders themselves.</summary>
internal sealed class FolderAnalyzer(FolderTarget target, Lazy<TargetRules> rules, TimeProvider? time = null) : IAnalyzer
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public string Id => target.Id;

    public IReadOnlyList<AnalysisEntry> Analyze(CancellationToken cancellationToken)
    {
        var entries = new List<AnalysisEntry>();
        foreach (var folder in target.GetFolders())
        {
            AnalyzeFolder(folder, entries, cancellationToken);
        }

        return entries;
    }

    private void AnalyzeFolder(string targetFolder, List<AnalysisEntry> entries, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(targetFolder))
        {
            return;
        }

        using (TargetFolder.Open(targetFolder, rules.Value, out var obstacle))
        {
            if (obstacle is not null)
            {
                entries.Add(obstacle);
                return;
            }
        }

        var now = _time.GetUtcNow().ToFileTime();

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
                folder.Reason = rules.Value.CheckItem(folder.Path, current, target.MinimumAge, now);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Skip(folder, folder.Path, SkipReason.Unreadable);
                continue;
            }

            foreach (var child in children)
            {
                var path = Path.Join(folder.Path, child.Name);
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
