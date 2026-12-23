using System.ComponentModel;
using System.Diagnostics;
using CleanerChan.Core.Analysis;
using CleanerChan.Core.Browsers;
using CleanerChan.Core.Exclusions;
using CleanerChan.Core.Windows;

namespace CleanerChan.Core.Cleaning;

/// <summary>
/// The only place that deletes files and folders. The comments name the rules in docs/loeschregeln.md.
/// </summary>
internal sealed class FolderCleaner : ICleaner
{
    private readonly FolderTarget _target;
    private readonly Lazy<TargetRules> _rules;
    private readonly Func<Browser, bool> _isRunning;
    private readonly TimeProvider _time;

    public FolderCleaner(
        FolderTarget target, Lazy<TargetRules> rules, Func<Browser, bool> isRunning, TimeProvider? time = null)
    {
        _target = target;
        _rules = rules;
        _isRunning = isRunning;
        _time = time ?? TimeProvider.System;
    }

    public string Id => _target.Id;

    /// <summary>Called with the path right before each deletion, after all checks. Only for tests.</summary>
    internal Action<string>? BeforeDeletion { get; init; }

    public CleaningResult Clean(
        IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
    {
        var run = new Run(this, exclusions, cancellationToken);
        var remaining = items.ToList();
        foreach (var folder in _target.GetFolders())
        {
            // A5: the folder itself is no item. A1: items elsewhere are never touched.
            var isInFolder = remaining.ToLookup(item =>
                item.Location.Length > folder.Length && TargetRules.IsWithin(item.Location, folder));
            if (isInFolder[true].Any())
            {
                run.Clean(folder, isInFolder[true]);
                remaining = [.. isInFolder[false]];
            }
        }

        run.Skip(remaining, SkipReason.Missing);
        return run.GetResult();
    }

    /// <summary>A folder with everything in it that should be deleted.</summary>
    private sealed class Node(string name, string path)
    {
        public string Name => name;

        public string Path => path;

        /// <summary>Set if the folder itself should be deleted too.</summary>
        public FoundItem? Item { get; set; }

        public Dictionary<string, Node> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, FoundItem> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A folder that is being worked on.</summary>
    /// <param name="Obstacle">Why the folder itself has to stay, although its content may go.</param>
    private sealed record OpenFolder(OpenItem Handle, Node Node, IEnumerator<Node> Subfolders, SkipReason? Obstacle)
        : IDisposable
    {
        public void Dispose()
        {
            Subfolders.Dispose();
            Handle.Dispose();
        }
    }

    private sealed class Run(
        FolderCleaner cleaner, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
    {
        private static readonly TimeSpan BrowserCheckInterval = TimeSpan.FromMilliseconds(500);
        private static readonly string[] DatabaseSuffixes = ["-wal", "-shm", "-journal"];

        private readonly TargetRules _rules = cleaner._rules.Value;
        private readonly long _now = cleaner._time.GetUtcNow().ToFileTime();
        private readonly List<SkippedItem> _skipped = [];
        private Stopwatch? _sinceBrowserCheck;
        private bool _isBrowserRunning;
        private int _files;
        private int _folders;
        private long _bytes;
        private bool _wasCancelled;

        public CleaningResult GetResult() => new(_files, _folders, _bytes, _skipped, _wasCancelled);

        public void Skip(IEnumerable<FoundItem> items, SkipReason reason)
        {
            foreach (var item in items)
            {
                Skip(item, reason);
            }
        }

        public void Clean(string folder, IEnumerable<FoundItem> items)
        {
            if (IsStopped())
            {
                return;
            }

            if (_isBrowserRunning)
            {
                Skip(items, SkipReason.BrowserRunning);
                return;
            }

            using var opened = TargetFolder.Open(folder, _rules, out var obstacle);
            if (opened is null)
            {
                Skip(items, obstacle!.Reason);
                return;
            }

            var open = new Stack<OpenFolder>();
            try
            {
                var root = BuildTree(folder, items);
                open.Push(new OpenFolder(opened.Folder, root, root.Folders.Values.GetEnumerator(), null));
                DeleteFiles(open.Peek(), folder);
                while (open.TryPeek(out var current) && !IsStopped())
                {
                    if (current.Subfolders.MoveNext())
                    {
                        if (Open(current, current.Subfolders.Current, folder) is { } subfolder)
                        {
                            open.Push(subfolder);
                            DeleteFiles(subfolder, folder);
                        }
                    }
                    else
                    {
                        DeleteFolder(current, folder);
                        open.Pop().Dispose();
                    }
                }
            }
            finally
            {
                foreach (var left in open)
                {
                    left.Dispose();
                }
            }
        }

        private Node BuildTree(string folder, IEnumerable<FoundItem> items)
        {
            var root = new Node("", folder);
            foreach (var item in items)
            {
                var names = item.Location[(folder.Length + 1)..].Split('\\');
                if (!names.All(OpenItem.IsValidName))
                {
                    Skip(item, SkipReason.Refused);
                    continue;
                }

                var node = root;
                foreach (var name in item.IsDirectory ? names : names[..^1])
                {
                    if (!node.Folders.TryGetValue(name, out var next))
                    {
                        node.Folders[name] = next = new Node(name, Path.Join(node.Path, name));
                    }

                    node = next;
                }

                if (item.IsDirectory)
                {
                    node.Item = item;
                }
                else
                {
                    node.Files[names[^1]] = item;
                }
            }

            return root;
        }

        /// <summary>Returns null if nothing in the folder can be deleted.</summary>
        private OpenFolder? Open(OpenFolder parent, Node node, string target)
        {
            OpenItem? handle = null;
            try
            {
                SkipReason? obstacle = null;
                try
                {
                    handle = parent.Handle.OpenFolder(node.Name, forDeletion: node.Item is not null);
                }
                catch (Win32Exception error) when (node.Item is not null)
                {
                    // Another program may use the folder. Its content can still go.
                    obstacle = WindowsErrors.ToReason(error);
                    handle = parent.Handle.OpenFolder(node.Name, forDeletion: false);
                }

                var entry = handle.ReadEntry(out _);
                var misplaced = entry.IsRedirection ? SkipReason.Redirected : CheckPlace(handle, target, isFolder: true);
                if (misplaced is not null)
                {
                    SkipAll(node, misplaced.Value);
                    return null;
                }

                // B6: checked now, because emptying the folder changes its times.
                if (node.Item is not null)
                {
                    obstacle ??= Check(node.Item, entry);
                }

                var result = new OpenFolder(handle, node, node.Folders.Values.GetEnumerator(), obstacle);
                handle = null;
                return result;
            }
            catch (Win32Exception error)
            {
                SkipAll(node, WindowsErrors.ToReason(error));
                return null;
            }
            finally
            {
                handle?.Dispose();
            }
        }

        private void DeleteFiles(OpenFolder folder, string target)
        {
            if (folder.Node.Files.Count == 0)
            {
                return;
            }

            HashSet<string> existing;
            try
            {
                existing = folder.Handle.List().Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (IOException)
            {
                Skip(folder.Node.Files.Values, SkipReason.Unreadable);
                return;
            }

            // B11: a database and the files that belong to it go together or not at all.
            foreach (var group in folder.Node.Files.GroupBy(file => GetDatabaseName(file.Key), StringComparer.OrdinalIgnoreCase))
            {
                if (IsStopped())
                {
                    return;
                }

                if (_isBrowserRunning)
                {
                    Skip(group.Select(file => file.Value), SkipReason.BrowserRunning);
                    continue;
                }

                var selected = group.ToDictionary(StringComparer.OrdinalIgnoreCase);
                var isComplete = DatabaseSuffixes.Prepend("").Select(suffix => group.Key + suffix)
                    .All(name => selected.ContainsKey(name) || !existing.Contains(name));
                if (isComplete)
                {
                    DeleteTogether(folder, selected, target);
                }
                else
                {
                    Skip(selected.Values, SkipReason.PartOfDatabase);
                }
            }
        }

        private void DeleteTogether(OpenFolder folder, Dictionary<string, FoundItem> files, string target)
        {
            var open = new List<(OpenItem Handle, FoundItem Item, int LinkCount)>();
            var marked = 0;
            FoundItem? failed = null;
            var reason = SkipReason.Refused;
            try
            {
                // The database itself comes first. Without it, the others are harmless.
                foreach (var (name, item) in files.OrderBy(file => file.Key.Length))
                {
                    failed = item;
                    var handle = folder.Handle.OpenFile(name);
                    open.Add((handle, item, 0));
                    var entry = handle.ReadEntry(out var linkCount);
                    open[^1] = (handle, item, linkCount);
                    if (Check(item, entry) is { } obstacle)
                    {
                        reason = obstacle;
                        return;
                    }
                }

                foreach (var (handle, item, _) in open)
                {
                    failed = item;
                    if (CheckPlace(handle, target, isFolder: false) is { } misplaced)
                    {
                        reason = misplaced;
                        return;
                    }

                    cleaner.BeforeDeletion?.Invoke(item.Location);
                    handle.SetDeleted(true);
                    marked++;
                }

                failed = null;
                _files += open.Count;
                _bytes += open.Where(file => file.LinkCount == 1).Sum(file => file.Item.SizeInBytes);
            }
            catch (Win32Exception error)
            {
                reason = WindowsErrors.ToReason(error);
            }
            finally
            {
                if (failed is not null)
                {
                    foreach (var (handle, _, _) in open.Take(marked))
                    {
                        try
                        {
                            handle.SetDeleted(false);
                        }
                        catch (Win32Exception)
                        {
                            // Not known to happen while the file is open. The others must still be taken back.
                        }
                    }

                    Skip(failed, reason);
                    Skip(files.Values.Where(item => item != failed), SkipReason.PartOfDatabase);
                }

                foreach (var (handle, _, _) in open)
                {
                    handle.Dispose();
                }
            }
        }

        private void DeleteFolder(OpenFolder folder, string target)
        {
            if (folder.Node.Item is not { } item)
            {
                return;
            }

            if (folder.Obstacle is { } obstacle)
            {
                Skip(item, obstacle);
                return;
            }

            try
            {
                if (_isBrowserRunning)
                {
                    Skip(item, SkipReason.BrowserRunning);
                    return;
                }

                if (CheckPlace(folder.Handle, target, isFolder: true) is { } misplaced)
                {
                    Skip(item, misplaced);
                    return;
                }

                cleaner.BeforeDeletion?.Invoke(item.Location);
                folder.Handle.SetDeleted(true);
                _folders++;
            }
            catch (Win32Exception error)
            {
                Skip(item, WindowsErrors.ToReason(error));
            }
        }

        private SkipReason? Check(FoundItem item, DirectoryEntry entry)
        {
            if (exclusions.Any(exclusion => exclusion.CoversPath(item.Location)))
            {
                return SkipReason.Excluded;
            }

            // B5: only what the preview has shown. The size of a folder means nothing.
            if (entry.Version != item.Version || (!item.IsDirectory && entry.Size != item.SizeInBytes))
            {
                return SkipReason.Changed;
            }

            return _rules.CheckItem(item.Location, entry, cleaner._target.MinimumAge, _now);
        }

        // B4: comes on top of opening everything by handle.
        private SkipReason? CheckPlace(OpenItem item, string target, bool isFolder)
        {
            var path = item.ReadFinalPath();
            if (path.Length <= target.Length || !TargetRules.IsWithin(path, target))
            {
                return SkipReason.Redirected;
            }

            return (isFolder ? _rules.IsProtectedFolder(path) : _rules.IsProtectedFile(path)) ? SkipReason.Protected : null;
        }

        private bool IsStopped()
        {
            // B7: the browser could be started at any time.
            if (cleaner._target.Browser is { } browser
                && !_isBrowserRunning
                && !(_sinceBrowserCheck?.Elapsed < BrowserCheckInterval))
            {
                _isBrowserRunning = cleaner._isRunning(browser);
                _sinceBrowserCheck = Stopwatch.StartNew();
            }

            return _wasCancelled |= cancellationToken.IsCancellationRequested;
        }

        private void SkipAll(Node node, SkipReason reason)
        {
            var nodes = new Stack<Node>([node]);
            while (nodes.TryPop(out var current))
            {
                Skip(current.Files.Values, reason);
                if (current.Item is not null)
                {
                    Skip(current.Item, reason);
                }

                foreach (var folder in current.Folders.Values)
                {
                    nodes.Push(folder);
                }
            }
        }

        private void Skip(FoundItem item, SkipReason reason) => _skipped.Add(new SkippedItem(item.Location, reason));

        private static string GetDatabaseName(string file)
        {
            var suffix = Array.Find(DatabaseSuffixes, suffix => file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            return file[..^(suffix?.Length ?? 0)];
        }
    }
}
