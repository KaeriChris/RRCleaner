using System.ComponentModel;
using System.Diagnostics;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Updates;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Cleaning;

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

    /// <summary>Runs the questions during the deletion. Only tests set it.</summary>
    internal TaskScheduler? WatchScheduler { get; init; }

    public CleaningResult Clean(
        IEnumerable<FoundItem> items, IReadOnlyCollection<Exclusion> exclusions, CancellationToken cancellationToken)
    {
        var run = new Run(this, exclusions, cancellationToken);
        var remaining = items.ToList();
        using var watch = remaining.Count > 0 ? run.StartWatch() : null;
        foreach (var place in _target.GetPlaces())
        {
            // A5: the folder itself is no item. A1: items elsewhere are never touched.
            var isInPlace = remaining.ToLookup(item => place.Contains(item.Location));
            if (isInPlace[true].Any())
            {
                run.Clean(place, isInPlace[true]);
                remaining = [.. isInPlace[false]];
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
        private RestartList _restartList = RestartList.Empty;
        private Stopwatch? _sinceBrowserCheck;
        private UpdateWatch? _watch;

        // Set as soon as nothing more may be deleted, or nothing more in the current folder (PartOfUsedFolder).
        private SkipReason? _obstacle;
        private bool _isInCheckedFolder;
        private int _files;
        private int _folders;
        private long _bytes;
        private bool _wasCancelled;

        public CleaningResult GetResult() => new(_files, _folders, _bytes, _skipped, _wasCancelled);

        /// <summary>C8: asks before the deletion and then goes on asking until the result is disposed.</summary>
        public UpdateWatch? StartWatch()
        {
            if (cleaner._target.FindObstacle is not { } findObstacle)
            {
                return null;
            }

            try
            {
                _obstacle = UpdateWatch.Ask(findObstacle, UpdateWatch.FirstLimit, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _wasCancelled = true;
            }

            return _watch = _obstacle is null && !_wasCancelled
                ? new UpdateWatch(findObstacle, cleaner._time, scheduler: cleaner.WatchScheduler)
                : null;
        }

        public void Skip(IEnumerable<FoundItem> items, SkipReason reason)
        {
            foreach (var item in items)
            {
                Skip(item, reason);
            }
        }

        public void Clean(TargetPlace place, IEnumerable<FoundItem> items)
        {
            if (IsStopped())
            {
                return;
            }

            if (_obstacle is { } obstacle)
            {
                Skip(items, obstacle);
                return;
            }

            using var opened = TargetFolder.Open(place, _rules, out var closed);
            if (opened is null)
            {
                Skip(items, closed!.Reason);
                return;
            }

            _restartList = opened.RestartList;

            var open = new Stack<OpenFolder>();
            try
            {
                var root = BuildTree(place.Folder, items);
                open.Push(new OpenFolder(opened.Folder, root, root.Folders.Values.GetEnumerator(), null));
                DeleteFiles(open.Peek(), place);
                while (open.TryPeek(out var current) && !IsStopped())
                {
                    if (current.Node == root)
                    {
                        LeaveFolder();
                    }

                    if (current.Subfolders.MoveNext())
                    {
                        if (cleaner._target.FindWhole(place.Folder, current.Subfolders.Current.Path) is not null)
                        {
                            DeleteWhole(current, current.Subfolders.Current, place);
                        }
                        else if ((current.Node != root || EnterFolder(current.Handle, current.Subfolders.Current))
                            && Open(current, current.Subfolders.Current, place) is { } subfolder)
                        {
                            open.Push(subfolder);
                            DeleteFiles(subfolder, place);
                        }
                    }
                    else
                    {
                        DeleteFolder(current, place);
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

        /// <summary>B7: checks everything in a folder of the target before the first file in it goes.</summary>
        /// <returns>False if the folder has to stay as a whole.</returns>
        private bool EnterFolder(OpenItem parent, Node folder)
        {
            if (!cleaner._target.KeepsUsedFolders || _obstacle is not null)
            {
                return true;
            }

            try
            {
                if (Usage.Find(parent, folder.Path, isDirectory: true, allowsReadOnly: false, cancellationToken)
                    is not { } used)
                {
                    _isInCheckedFolder = true;
                    return true;
                }

                if (used == new SkippedItem(folder.Path, SkipReason.Missing))
                {
                    SkipAll(folder, SkipReason.Missing);
                    return false;
                }

                // Named even if the preview has not shown it, because it is the reason for all others.
                _skipped.Add(used);
                SkipAll(folder, SkipReason.PartOfUsedFolder, except: used.Location);
            }
            catch (OperationCanceledException)
            {
                _wasCancelled = true;
            }

            return false;
        }

        private void LeaveFolder()
        {
            _isInCheckedFolder = false;
            if (_obstacle == SkipReason.PartOfUsedFolder)
            {
                _obstacle = null;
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

                // In a folder that tells upper and lower case apart, two names can mean the same here.
                if (item.IsDirectory ? node.Item is not null : !node.Files.TryAdd(names[^1], item))
                {
                    Skip(item, SkipReason.Refused);
                }
                else if (item.IsDirectory)
                {
                    node.Item = item;
                }
            }

            return root;
        }

        /// <summary>Returns null if nothing in the folder can be deleted.</summary>
        private OpenFolder? Open(OpenFolder parent, Node node, TargetPlace place)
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
                var misplaced = entry.IsRedirection ? SkipReason.Redirected : CheckPlace(handle, place, isFolder: true);
                if (misplaced is not null)
                {
                    SkipAll(node, misplaced.Value);
                    return null;
                }

                // B6: checked now, because emptying the folder changes its times.
                if (node.Item is not null)
                {
                    NoticeUse(obstacle);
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

        private void DeleteFiles(OpenFolder folder, TargetPlace place)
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

                if (_obstacle is { } obstacle)
                {
                    Skip(group.Select(file => file.Value), obstacle);
                    continue;
                }

                var selected = group.ToDictionary(StringComparer.OrdinalIgnoreCase);
                var isComplete = DatabaseSuffixes.Prepend("").Select(suffix => group.Key + suffix)
                    .All(name => selected.ContainsKey(name) || !existing.Contains(name));
                if (isComplete)
                {
                    // The database itself comes first. Without it, the others are harmless.
                    DeleteTogether(
                        [.. selected.OrderBy(file => file.Key.Length).Select(file => (folder.Handle, file.Key, file.Value))],
                        place,
                        SkipReason.PartOfDatabase);
                }
                else
                {
                    Skip(selected.Values, SkipReason.PartOfDatabase);
                }
            }
        }

        /// <param name="reasonForOthers">Why the other files stay if one has to.</param>
        /// <returns>False if all files stay.</returns>
        private bool DeleteTogether(
            List<(OpenItem Folder, string Name, FoundItem Item)> files, TargetPlace place, SkipReason reasonForOthers)
        {
            var open = new List<(OpenItem Handle, FoundItem Item, int LinkCount)>();
            var marked = 0;
            FoundItem? failed = null;
            var reason = SkipReason.Refused;
            try
            {
                foreach (var (folder, name, item) in files)
                {
                    failed = item;
                    var handle = folder.OpenFile(name);
                    open.Add((handle, item, 0));
                    var entry = handle.ReadEntry(out var linkCount);
                    open[^1] = (handle, item, linkCount);
                    if (Check(item, entry) is { } obstacle)
                    {
                        reason = obstacle;
                        return false;
                    }
                }

                // Opening may have taken a while.
                if (IsStopped() || _obstacle is not null)
                {
                    failed = null;
                    if (!_wasCancelled)
                    {
                        Skip(open.Select(file => file.Item), _obstacle!.Value);
                    }

                    return false;
                }

                foreach (var (handle, item, _) in open)
                {
                    failed = item;
                    if (CheckPlace(handle, place, isFolder: false) is { } misplaced)
                    {
                        reason = misplaced;
                        return false;
                    }

                    cleaner.BeforeDeletion?.Invoke(item.Location);
                    handle.SetDeleted(true);
                    marked++;
                }

                failed = null;
                _files += open.Count;
                _bytes += open.Where(file => file.LinkCount == 1).Sum(file => file.Item.SizeInBytes);
                return true;
            }
            catch (Win32Exception error)
            {
                reason = WindowsErrors.ToReason(error);
                return false;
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
                    Skip(files.Select(file => file.Item).Where(item => item != failed), reasonForOthers);
                }

                foreach (var (handle, _, _) in open)
                {
                    handle.Dispose();
                }
            }
        }

        /// <summary>
        /// C8: deletes the folder with everything in it, or nothing of it. For that, all of it is open at the same time
        /// before the first file goes.
        /// </summary>
        private void DeleteWhole(OpenFolder parent, Node whole, TargetPlace place)
        {
            var folders = new List<(OpenItem Handle, Node Node)>();
            var waiting = new Stack<(OpenItem Parent, Node Node)>([(parent.Handle, whole)]);
            try
            {
                while (waiting.TryPop(out var next))
                {
                    if (IsStopped())
                    {
                        return;
                    }

                    if ((_obstacle ?? Open(next.Parent, next.Node)) is { } obstacle)
                    {
                        // The one that is to blame gets the reason. If it is no item itself, everything gets it.
                        if (_obstacle is null && next.Node.Item is { } failed)
                        {
                            Skip(failed, obstacle);
                            SkipAll(whole, SkipReason.PartOfUpdate, except: failed.Location);
                        }
                        else
                        {
                            SkipAll(whole, obstacle);
                        }

                        return;
                    }
                }

                var files = folders.SelectMany(folder =>
                    folder.Node.Files.Select(file => (folder.Handle, file.Key, file.Value))).ToList();
                if (!DeleteTogether(files, place, SkipReason.PartOfUpdate))
                {
                    if (!_wasCancelled)
                    {
                        Skip(folders.Select(folder => folder.Node.Item!), _obstacle ?? SkipReason.PartOfUpdate);
                    }

                    return;
                }

                // Backwards, so that each folder comes after its subfolders.
                for (var i = folders.Count - 1; i >= 0; i--)
                {
                    var (handle, node) = folders[i];
                    try
                    {
                        cleaner.BeforeDeletion?.Invoke(node.Path);
                        handle.SetDeleted(true);
                        _folders++;
                    }
                    catch (Win32Exception error)
                    {
                        Skip(node.Item!, WindowsErrors.ToReason(error));
                    }

                    // Only now it is really gone, and the folder above is empty.
                    handle.Dispose();
                }
            }
            finally
            {
                foreach (var (handle, _) in folders)
                {
                    handle.Dispose();
                }
            }

            // Returns why the folder has to stay, and everything else with it.
            SkipReason? Open(OpenItem parent, Node node)
            {
                if (node.Item is null)
                {
                    return SkipReason.Changed;
                }

                try
                {
                    var handle = parent.OpenFolder(node.Name, forDeletion: true);
                    folders.Add((handle, node));
                    var obstacle = Check(node.Item, handle.ReadEntry(out _)) ?? CheckPlace(handle, place, isFolder: true);
                    if (obstacle is not null)
                    {
                        return obstacle;
                    }

                    // Something in it may be new, or the preview has left it out.
                    if (!handle.List().All(entry =>
                        entry.IsDirectory ? node.Folders.ContainsKey(entry.Name) : node.Files.ContainsKey(entry.Name)))
                    {
                        return SkipReason.Changed;
                    }

                    foreach (var folder in node.Folders.Values)
                    {
                        waiting.Push((handle, folder));
                    }

                    return null;
                }
                catch (Win32Exception error)
                {
                    return WindowsErrors.ToReason(error);
                }
                catch (IOException)
                {
                    return SkipReason.Unreadable;
                }
            }
        }

        private void DeleteFolder(OpenFolder folder, TargetPlace place)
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
                if (_obstacle is { } late)
                {
                    Skip(item, late);
                    return;
                }

                if (CheckPlace(folder.Handle, place, isFolder: true) is { } misplaced)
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

            // C8
            if (cleaner._target.Collections is not null
                && cleaner._target.GetFolders().Any(folder => cleaner._target.IsCollection(folder, item.Location)))
            {
                return SkipReason.Protected;
            }

            // B14
            if (_restartList.Covers(item.Location) || (item.IsDirectory && _restartList.NeedsFolder(item.Location)))
            {
                return SkipReason.NeededForRestart;
            }

            // B5: only what the preview has shown. The size of a folder means nothing.
            if (entry.Version != item.Version || (!item.IsDirectory && entry.Size != item.SizeInBytes))
            {
                return SkipReason.Changed;
            }

            return _rules.CheckItem(item.Location, entry, cleaner._target.MinimumAge, _now);
        }

        // B4: comes on top of opening everything by handle.
        private SkipReason? CheckPlace(OpenItem item, TargetPlace place, bool isFolder)
        {
            var path = item.ReadFinalPath();
            if (!place.Contains(path))
            {
                return SkipReason.Redirected;
            }

            return (isFolder ? _rules.IsProtectedFolder(path) : _rules.IsProtectedFile(path)) ? SkipReason.Protected : null;
        }

        private bool IsStopped()
        {
            // B7: the browser could be started at any time.
            if (cleaner._target.Browser is { } browser
                && _obstacle is null
                && !(_sinceBrowserCheck?.Elapsed < BrowserCheckInterval))
            {
                _obstacle = cleaner._isRunning(browser) ? SkipReason.BrowserRunning : null;
                _sinceBrowserCheck = Stopwatch.StartNew();
            }

            _obstacle ??= _watch?.Obstacle;
            return _wasCancelled |= cancellationToken.IsCancellationRequested;
        }

        private void SkipAll(Node node, SkipReason reason, string? except = null)
        {
            var nodes = new Stack<Node>([node]);
            while (nodes.TryPop(out var current))
            {
                Skip(current.Files.Values.Where(item => !IsExcepted(item)), reason);
                if (current.Item is not null && !IsExcepted(current.Item))
                {
                    Skip(current.Item, reason);
                }

                foreach (var folder in current.Folders.Values)
                {
                    nodes.Push(folder);
                }
            }

            bool IsExcepted(FoundItem item) => string.Equals(item.Location, except, StringComparison.OrdinalIgnoreCase);
        }

        private void Skip(FoundItem item, SkipReason reason)
        {
            _skipped.Add(new SkippedItem(item.Location, reason));
            NoticeUse(reason);
        }

        // B7: someone has begun to use the folder after the check. For a DLL that is loaded, Windows refuses the deletion.
        private void NoticeUse(SkipReason? reason)
        {
            if (_isInCheckedFolder && reason is (SkipReason.InUse or SkipReason.Refused))
            {
                _obstacle ??= SkipReason.PartOfUsedFolder;
            }
        }

        private static string GetDatabaseName(string file)
        {
            var suffix = Array.Find(DatabaseSuffixes, suffix => file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            return file[..^(suffix?.Length ?? 0)];
        }
    }
}
