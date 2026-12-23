using System.Text;
using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;

namespace RRCleaner.Core.Helper;

/// <summary>
/// What the interface and the helper say to each other. The interface only sends fixed lines of text such as
/// "delete windows.temp" (rule C1). The helper answers analyses and deletions, but nothing else.
/// </summary>
internal static class HelperProtocol
{
    public const string Analyze = "analyze ";
    public const string Delete = "delete ";
    public const string Cancel = "cancel";

    /// <summary>No command is longer.</summary>
    public const int MaximumLineLength = 64;

    private const byte Failure = 0;
    private const byte Success = 1;

    private const byte FoundFile = 0;
    private const byte FoundFolder = 1;
    private const byte Skipped = 2;

    /// <summary>The name depends on the interface, so the helper needs no parameter to find it.</summary>
    /// <param name="processId">The process of the interface.</param>
    public static string GetPipeName(int processId) => $"RRCleaner.Helper.{processId}";

    public static byte[] ToLine(string command) => Encoding.ASCII.GetBytes(command + "\n");

    public static byte[] WriteFailure() => Write(writer => writer.Write(Failure));

    public static byte[] WriteEntries(IReadOnlyCollection<AnalysisEntry> entries) => Write(writer =>
    {
        writer.Write(Success);
        WriteEntries(writer, entries);
    });

    public static byte[] WriteResult(CleaningResult result) => Write(writer =>
    {
        writer.Write(Success);
        writer.Write(result.DeletedFiles);
        writer.Write(result.DeletedFolders);
        writer.Write(result.FreedBytes);
        writer.Write(result.WasCancelled);
        WriteEntries(writer, result.Skipped);
    });

    /// <exception cref="IOException">The helper has failed or ended.</exception>
    public static List<AnalysisEntry> ReadEntries(BinaryReader reader)
    {
        CheckSuccess(reader);
        return ReadAllEntries(reader);
    }

    /// <exception cref="IOException">The helper has failed or ended.</exception>
    public static CleaningResult ReadResult(BinaryReader reader)
    {
        CheckSuccess(reader);
        var files = reader.ReadInt32();
        var folders = reader.ReadInt32();
        var bytes = reader.ReadInt64();
        var wasCancelled = reader.ReadBoolean();
        return new CleaningResult(files, folders, bytes, [.. ReadAllEntries(reader).OfType<SkippedItem>()], wasCancelled);
    }

    private static byte[] Write(Action<BinaryWriter> write)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        write(writer);
        writer.Flush();
        return buffer.ToArray();
    }

    private static void WriteEntries(BinaryWriter writer, IReadOnlyCollection<AnalysisEntry> entries)
    {
        writer.Write(entries.Count);
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case FoundItem item:
                    writer.Write(item.IsDirectory ? FoundFolder : FoundFile);
                    WriteText(writer, item.Location);
                    writer.Write(item.SizeInBytes);
                    writer.Write(item.Version.FileId);
                    writer.Write(item.Version.LastWriteTime);
                    writer.Write(item.Version.ChangeTime);
                    break;
                case SkippedItem item:
                    writer.Write(Skipped);
                    WriteText(writer, item.Location);
                    writer.Write((int)item.Reason);
                    break;
                default:
                    throw new NotSupportedException();
            }
        }
    }

    private static List<AnalysisEntry> ReadAllEntries(BinaryReader reader)
    {
        var entries = new List<AnalysisEntry>();
        for (var count = reader.ReadInt32(); count > 0; count--)
        {
            var kind = reader.ReadByte();
            var location = ReadText(reader);
            entries.Add(kind switch
            {
                FoundFile or FoundFolder => new FoundItem(
                    location,
                    reader.ReadInt64(),
                    kind == FoundFolder,
                    new ItemVersion(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64())),
                Skipped => new SkippedItem(location, (SkipReason)reader.ReadInt32()),
                _ => throw new IOException("The helper sent something unknown."),
            });
        }

        return entries;
    }

    // Names on NTFS may contain halves of characters, which UTF-8 cannot represent.
    private static void WriteText(BinaryWriter writer, string text)
    {
        writer.Write(text.Length);
        foreach (var character in text)
        {
            writer.Write((ushort)character);
        }
    }

    private static string ReadText(BinaryReader reader)
    {
        const int MaximumLength = 1 << 15; // No path in Windows is longer.
        var length = reader.ReadInt32();
        if (length is < 0 or > MaximumLength)
        {
            throw new IOException("The helper sent something unknown.");
        }

        var text = new StringBuilder(length);
        for (; length > 0; length--)
        {
            text.Append((char)reader.ReadUInt16());
        }

        return text.ToString();
    }

    private static void CheckSuccess(BinaryReader reader)
    {
        if (reader.ReadByte() != Success)
        {
            throw new IOException("The helper has failed.");
        }
    }
}
