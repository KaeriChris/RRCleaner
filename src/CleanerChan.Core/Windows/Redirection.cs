namespace CleanerChan.Core.Windows;

internal static class Redirection
{
    /// <summary>
    /// Returns the first junction, symbolic link or other redirection found at the path or in a folder above it,
    /// or null if there is none.
    /// </summary>
    public static string? Find(string path)
    {
        for (var folder = new DirectoryInfo(path); folder.Parent is not null; folder = folder.Parent)
        {
            if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return folder.FullName;
            }
        }

        return null;
    }
}
