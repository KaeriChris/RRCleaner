using CleanerChan.Core.Analysis;

namespace CleanerChan.Core.Windows;

/// <summary>
/// One file or folder, as listed in its folder or read from its own handle. Times are raw Windows file times.
/// </summary>
internal sealed record DirectoryEntry(
    string Name, FileAttributes Attributes, long Size, long CreationTime, ItemVersion Version)
{
    // Cloud placeholders that Windows may show without the usual attribute (FILE_ATTRIBUTE_RECALL_ON_...).
    private const FileAttributes Redirections =
        FileAttributes.ReparsePoint | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    public bool IsDirectory => Attributes.HasFlag(FileAttributes.Directory);

    public bool IsReadOnly => Attributes.HasFlag(FileAttributes.ReadOnly);

    public bool IsRedirection => (Attributes & Redirections) != 0;
}
