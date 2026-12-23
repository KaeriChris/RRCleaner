using System.Security.Principal;

namespace RRCleaner.Core.Windows;

/// <summary>
/// Shows that the program is running for this user, in whatever session. Two windows would overwrite each other's
/// exclusions, and one would delete without knowing those of the other.
/// </summary>
public static class SingleInstance
{
    /// <summary>Returns null if the program is already running. Otherwise the result must be kept until the end.</summary>
    public static IDisposable? TryStart()
    {
        using var user = WindowsIdentity.GetCurrent();
        return TryStart($"RRCleaner.{user.User}");
    }

    internal static IDisposable? TryStart(string name)
    {
        try
        {
            var options = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false };
            var mark = new Mutex(initiallyOwned: false, name, options, out var isFirst);
            if (isFirst)
            {
                return mark;
            }

            mark.Dispose();
            return null;
        }
        catch (Exception error)
            when (error is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            // The name is taken by something else, so nobody can tell.
            return null;
        }
    }
}
