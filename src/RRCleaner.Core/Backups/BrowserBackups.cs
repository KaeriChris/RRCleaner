using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Browsers;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Exclusions;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Backups;

/// <summary>
/// Saves all data of a browser in one file and puts it back later. Follows section G in docs/loeschregeln.md.
/// All methods may take long and block the calling thread.
/// </summary>
public sealed class BrowserBackups
{
    public const string FileEnding = ".rrbackup";

    private const int DiskFullError = 112;
    private const int HandleDiskFullError = 39;

    private readonly BrowserProfileFinder _finder;
    private readonly Lazy<TargetRules> _rules;
    private readonly Func<Browser, bool> _isRunning;

    internal BrowserBackups(UserFolders folders, Lazy<TargetRules> rules, Func<Browser, bool> isRunning)
    {
        _finder = new BrowserProfileFinder(folders);
        _rules = rules;
        _isRunning = isRunning;
    }

    /// <summary>Called before each time a folder is renamed. Only for tests.</summary>
    internal Action<string>? BeforeRename { get; init; }

    /// <exception cref="InvalidOperationException">
    /// The program has administrator rights. The current user may then be someone else.
    /// </exception>
    public static BrowserBackups ForCurrentUser() => Environment.IsPrivilegedProcess
        ? throw new InvalidOperationException("Browser data is never copied or changed with administrator rights.")
        : new BrowserBackups(
            UserFolders.OfCurrentUser(), new Lazy<TargetRules>(() => new TargetRules()), BrowserProcesses.IsRunning);

    /// <summary>Tells what earlier restorations have left. Unknown counts as nothing.</summary>
    public BackupRemains FindRemains(Browser browser)
    {
        var root = _finder.GetRoot(browser);
        return new BackupRemains(
            Directory.Exists(root + BrowserFolder.PreviousEnding),
            Directory.Exists(root + BrowserFolder.RemnantEnding),
            Directory.Exists(root));
    }

    /// <summary>Creates a new file and reads it again as a check. Never replaces an existing one.</summary>
    /// <param name="folder">Any folder that the user has chosen.</param>
    public BackupResult Create(
        Browser browser, string folder, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        string? path = null;
        var isComplete = false;
        try
        {
            var problem = Run(() =>
            {
                CheckClosed(browser);
                using var place = BrowserFolder.Open(_finder.GetRoot(browser), _rules.Value);
                using var root = place.OpenFolder(place.Name);
                if (OpenItem.FindFinalPath(folder) is { } final && TargetRules.IsWithin(final, root.ReadFinalPath()))
                {
                    throw new BackupException(BackupProblem.CannotWrite);
                }

                var before = FolderSnapshot.Take(root, cancellationToken);
                var info = new BackupInfo(
                    browser, DateTime.UtcNow, ReadVersion(browser, root), before.FileCount, before.SizeInBytes);

                // Copying is about one half, checking the other.
                using (var file = CreateFile(browser, folder, out path))
                {
                    try
                    {
                        using var writer = new BackupWriter(file, info);
                        new FolderCopier(writer, new Steps(progress, 0, 2 * info.SizeInBytes), cancellationToken).Copy(root, 0);
                        writer.Finish();
                        file.Flush(flushToDisk: true);
                    }
                    catch (IOException error)
                    {
                        throw new BackupException(IsDiskFull(error) ? BackupProblem.DiskFull : BackupProblem.CannotWrite, error);
                    }
                    catch (Win32Exception error) when (WindowsErrors.ToReason(error) == SkipReason.Missing)
                    {
                        throw new BackupException(BackupProblem.Changed, error);
                    }
                }

                // The browser may have run for a moment. Files from before and after that would not fit together.
                CheckClosed(browser);
                if (!FolderSnapshot.Take(root, cancellationToken).Equals(before))
                {
                    throw new BackupException(BackupProblem.Changed);
                }

                using var source = OpenBackup(path);
                using var reader = new BackupReader(source);
                reader.Visit(new BackupChecker(
                    new Steps(progress, info.SizeInBytes, 2 * info.SizeInBytes), cancellationToken));
                isComplete = true;
            });
            return new BackupResult(
                isComplete ? path : null, problem, isComplete && browser == Browser.Firefox && HasProfilesElsewhere());
        }
        finally
        {
            if (!isComplete && path is not null)
            {
                RemoveOwnFile(path);
            }
        }
    }

    /// <summary>Tells what is in a backup. That does not check the whole file.</summary>
    /// <param name="problem">Null on success.</param>
    /// <returns>Null if it cannot be used.</returns>
    public static BackupInfo? ReadInfo(string path, out BackupProblem? problem)
    {
        BackupInfo? info = null;
        problem = Run(() =>
        {
            using var file = OpenBackup(path);
            using var reader = new BackupReader(file);
            info = reader.Info;
        });
        return info;
    }

    /// <summary>
    /// Replaces all data of a browser by that of a backup. The data so far stays next to it, see <see cref="Undo"/>.
    /// It is only touched when the whole backup has been unpacked and checked.
    /// </summary>
    /// <param name="expected">What the user has seen and confirmed.</param>
    /// <param name="cancellationToken">Works until the data so far is touched.</param>
    /// <returns>Null on success.</returns>
    public BackupProblem? Restore(
        string path, BackupInfo expected, IProgress<double>? progress, CancellationToken cancellationToken) => Run(() =>
    {
        ArgumentNullException.ThrowIfNull(expected);
        using var file = OpenBackup(path);
        using var reader = new BackupReader(file);
        var info = reader.Info;
        if (info != expected)
        {
            throw new BackupException(BackupProblem.OtherBackup);
        }

        CheckClosed(info.Browser);
        using var place = BrowserFolder.Open(_finder.GetRoot(info.Browser), _rules.Value);
        if (place.Exists(place.PreviousName))
        {
            throw new BackupException(BackupProblem.PreviousExists);
        }

        var hasRoot = place.Exists(place.Name);
        if (hasRoot)
        {
            using var root = place.OpenFolder(place.Name);
            if (ReadVersion(info.Browser, root) is { } current && current < info.BrowserVersion)
            {
                throw new BackupException(BackupProblem.OlderBrowser);
            }
        }

        RemoveRemnant(place);
        try
        {
            if (new DriveInfo(place.PreviousPath).AvailableFreeSpace < info.SizeInBytes)
            {
                throw new BackupException(BackupProblem.DiskFull);
            }

            using (var target = place.Parent.CreateFolder(place.RemnantName))
            {
                using var unpacker = new BackupUnpacker(target, new Steps(progress, 0, info.SizeInBytes), cancellationToken);
                reader.Visit(unpacker);
            }

            cancellationToken.ThrowIfCancellationRequested();
            CheckClosed(info.Browser);
            if (hasRoot)
            {
                Rename(place, place.Name, place.PreviousName);
            }

            MoveIn(place, place.RemnantName, takeBack: hasRoot ? place.PreviousName : null);
        }
        catch
        {
            // Both together show that the restoration was interrupted. Then the way back has to stay the only one.
            if (!place.Exists(place.PreviousName))
            {
                place.Remove(place.RemnantName);
            }

            throw;
        }
    });

    /// <summary>Brings back the state from before the last restoration. The current one is deleted.</summary>
    /// <returns>Null on success.</returns>
    public BackupProblem? Undo(Browser browser) => Run(() =>
    {
        CheckClosed(browser);
        using var place = BrowserFolder.Open(_finder.GetRoot(browser), _rules.Value);
        if (!place.Exists(place.PreviousName))
        {
            throw new BackupException(BackupProblem.Missing);
        }

        // It is missing if a restoration was interrupted between its two last steps.
        var hasRoot = place.Exists(place.Name);
        var wasInterrupted = new BackupRemains(true, place.Exists(place.RemnantName), hasRoot).IsInterrupted;
        try
        {
            if (hasRoot)
            {
                RemoveRemnant(place);
                Rename(place, place.Name, place.RemnantName);
            }

            MoveIn(place, place.PreviousName, takeBack: hasRoot ? place.RemnantName : null);
        }
        catch when (wasInterrupted)
        {
            KeepInterrupted(place);
            throw;
        }

        // The previous state is back in any case. FindRemains tells if something is left.
        place.Remove(place.RemnantName);
    });

    /// <summary>Deletes the state from before the last restoration, and what an interrupted one has left.</summary>
    /// <returns>Null on success.</returns>
    public BackupProblem? RemoveRemains(Browser browser, IReadOnlyCollection<Exclusion> exclusions) => Run(() =>
    {
        using var place = BrowserFolder.Open(_finder.GetRoot(browser), _rules.Value);
        if (exclusions.Any(exclusion => exclusion.CoversPath(place.PreviousPath)
            || (exclusion.Kind != ExclusionKind.Site && TargetRules.IsWithin(exclusion.Value, place.PreviousPath))))
        {
            throw new BackupException(BackupProblem.Excluded);
        }

        if (place.Exists(place.PreviousName))
        {
            // After an interruption, this is the only copy, even if the browser has started anew since.
            if (new BackupRemains(true, place.Exists(place.RemnantName), place.Exists(place.Name)).IsInterrupted)
            {
                throw new BackupException(BackupProblem.Interrupted);
            }

            // Under the new name, nobody can bring it back when only a part of it is left.
            Rename(place, place.PreviousName, place.RemnantName);
        }

        RemoveRemnant(place);
    });

    /// <summary>Translates everything that can go wrong with files. Messages could name websites (rule D4).</summary>
    internal static BackupProblem? Run(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (BackupException error)
        {
            return error.Problem;
        }
        catch (OperationCanceledException)
        {
            return BackupProblem.Cancelled;
        }
        catch (CryptographicException)
        {
            return BackupProblem.CannotEncrypt;
        }
        catch (Win32Exception error)
        {
            return error.NativeErrorCode == DiskFullError
                ? BackupProblem.DiskFull
                : BrowserFolder.ToProblem(WindowsErrors.ToReason(error));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return IsDiskFull(error) ? BackupProblem.DiskFull : BackupProblem.Refused;
        }
    }

    private static bool IsDiskFull(Exception error) => (error.HResult & 0xFFFF) is DiskFullError or HandleDiskFullError;

    private static void RemoveRemnant(BrowserFolder place)
    {
        if (!place.Remove(place.RemnantName))
        {
            throw new BackupException(BackupProblem.Incomplete);
        }
    }

    /// <summary>
    /// Makes sure that the previous state still counts as the only copy after a failure, even if the browser creates a
    /// new folder. An empty remnant is enough for that.
    /// </summary>
    private static void KeepInterrupted(BrowserFolder place)
    {
        try
        {
            if (place.Exists(place.PreviousName) && !place.Exists(place.RemnantName))
            {
                place.Parent.CreateFolder(place.RemnantName).Dispose();
            }
        }
        catch (Win32Exception)
        {
            // The first failure is the one to report.
        }
    }

    /// <summary>Gives a folder the name that the browser uses. If that fails, the former one comes back.</summary>
    private void MoveIn(BrowserFolder place, string name, string? takeBack)
    {
        try
        {
            Rename(place, name, place.Name);
        }
        catch (Exception error) when (takeBack is not null && error is BackupException or Win32Exception)
        {
            try
            {
                Rename(place, takeBack!, place.Name);
            }
            catch (Exception second) when (second is BackupException or Win32Exception)
            {
                // Such as a browser that was started in between and has created a new folder.
                throw new BackupException(BackupProblem.Interrupted, second);
            }

            throw;
        }
    }

    private void Rename(BrowserFolder place, string name, string newName)
    {
        BeforeRename?.Invoke(newName);
        place.Rename(name, newName);
    }

    private void CheckClosed(Browser browser)
    {
        if (_isRunning(browser))
        {
            throw new BackupException(BackupProblem.BrowserRunning);
        }
    }

    private static FileStream OpenBackup(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new BackupException(BackupProblem.CannotRead, error);
        }
    }

    private static FileStream CreateFile(Browser browser, string folder, out string path)
    {
        var start = string.Create(CultureInfo.InvariantCulture, $"{browser}-{DateTime.Now:yyyy-MM-dd-HHmmss}");
        for (var number = 1; ; number++)
        {
            path = Path.Join(folder, (number == 1 ? start : $"{start}-{number}") + FileEnding);
            try
            {
                return new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (number < 10 && File.Exists(path))
            {
                // Another one from the same second. It must stay.
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Then the file is not ours and must stay.
                path = null!;
                throw new BackupException(IsDiskFull(error) ? BackupProblem.DiskFull : BackupProblem.CannotWrite, error);
            }
        }
    }

    /// <summary>A half backup must not stay, because it contains secrets and could be taken for a whole one.</summary>
    private static void RemoveOwnFile(string path)
    {
        try
        {
#pragma warning disable RS0030 // Created a moment ago by this program under a new name (rule G5).
            File.Delete(path);
#pragma warning restore RS0030
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Nobody can read it as a backup, because its end is missing.
        }
    }

    /// <summary>The version that used the data last. Null if unknown.</summary>
    private static Version? ReadVersion(Browser browser, OpenItem root)
    {
        switch (browser)
        {
            case Browser.Firefox:
                try
                {
                    using var profiles = root.OpenFolder("Profiles", forDeletion: false);
                    return profiles.ReadEntry(out _).IsRedirection
                        ? null
                        : ReadNewestVersion(profiles, "compatibility.ini", ParseFirefoxVersion);
                }
                catch (Win32Exception)
                {
                    return null;
                }

            case Browser.Opera or Browser.OperaGx:
                return ReadNewestVersion(root, "Preferences", ParseOperaVersion);
            default:
                return ParseVersion(ReadText(root, "Last Version")?.Trim());
        }
    }

    /// <summary>Asks each subfolder, because every profile has a version of its own.</summary>
    private static Version? ReadNewestVersion(OpenItem folder, string fileName, Func<string?, Version?> parse)
    {
        try
        {
            return folder.List().Where(entry => entry is { IsDirectory: true, IsRedirection: false })
                .Select(entry =>
                {
                    using var profile = folder.OpenFolder(entry.Name, forDeletion: false);
                    return parse(ReadText(profile, fileName));
                })
                .Max();
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            return null;
        }
    }

    private static Version? ParseVersion(string? text) => Version.TryParse(text, out var version) ? version : null;

    // Opera has no "Last Version". The entry is the version of Chromium in it and lies in one of the outer groups.
    private static Version? ParseOperaVersion(string? text)
    {
        try
        {
            using var json = JsonDocument.Parse(text ?? "{}");
            if (json.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return json.RootElement.EnumerateObject().Select(property => property.Value).Prepend(json.RootElement)
                .Where(group => group.ValueKind == JsonValueKind.Object)
                .Select(group => group.TryGetProperty("last_opera_version", out var value)
                    && value.ValueKind == JsonValueKind.String ? ParseVersion(value.GetString()) : null)
                .Max();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Such as "LastVersion=146.0.1_20251216121507/20251216121507". Test versions such as "147.0b3" stay unknown.
    private static Version? ParseFirefoxVersion(string? text)
    {
        const string Start = "LastVersion=";
        var line = text?.Split('\n').FirstOrDefault(line => line.StartsWith(Start, StringComparison.Ordinal));
        return ParseVersion(line?[Start.Length..].Split('_')[0]);
    }

    /// <summary>Returns null if there is no such file or if it is unusually large.</summary>
    private static string? ReadText(OpenItem folder, string name)
    {
        try
        {
            using var item = folder.OpenForReading(name);
            var entry = item.ReadEntry(out _);
            if (entry.IsRedirection || entry.Size > 1 << 25)
            {
                return null;
            }

            using var reader = new StreamReader(item.OpenStream(FileAccess.Read));
            return reader.ReadToEnd();
        }
        catch (Exception error) when (error is Win32Exception or IOException)
        {
            return null;
        }
    }

    /// <summary>Firefox can keep a profile in any folder. The backup does not contain it then.</summary>
    private bool HasProfilesElsewhere()
    {
        try
        {
            return File.ReadLines(Path.Join(_finder.GetRoot(Browser.Firefox), "profiles.ini"))
                .Any(line => line.Trim() == "IsRelative=0");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <param name="Path">The finished and checked file, or null if there is none.</param>
/// <param name="Problem">Null on success.</param>
/// <param name="MayMissProfiles">The browser has profiles in other folders. They are not in the backup.</param>
public sealed record BackupResult(string? Path, BackupProblem? Problem, bool MayMissProfiles = false);

/// <summary>What earlier restorations have left next to the data of a browser.</summary>
/// <param name="HasPrevious">The state from before the last restoration.</param>
/// <param name="HasRemnant">Something unfinished that is no longer needed.</param>
/// <param name="HasCurrent">False if the browser has no data, for example after an interruption.</param>
public sealed record BackupRemains(bool HasPrevious, bool HasRemnant, bool HasCurrent)
{
    /// <summary>
    /// A restoration stopped between its two last steps. The previous state is then the only copy, and what the browser
    /// has now is missing or newly created.
    /// </summary>
    public bool IsInterrupted => HasPrevious && (HasRemnant || !HasCurrent);
}
