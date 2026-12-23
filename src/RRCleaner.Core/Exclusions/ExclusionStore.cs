using System.Text.Json;
using System.Text.Json.Serialization;
using RRCleaner.Core.Windows;

namespace RRCleaner.Core.Exclusions;

/// <summary>
/// Keeps the exclusions in the user's profile and not next to the program, so that they survive a new version.
/// </summary>
public sealed class ExclusionStore(UserFolders folders)
{
    private readonly string _path = Path.Join(folders.LocalAppData, "RRCleaner", "exclusions.json");

    /// <exception cref="IOException">The file exists but cannot be read completely.</exception>
    public IReadOnlyList<Exclusion> Load()
    {
        List<Entry?>? entries;
        try
        {
            using var stream = File.OpenRead(_path);
            entries = JsonSerializer.Deserialize(stream, ExclusionJson.Default.ListEntry);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception error) when (error is JsonException or UnauthorizedAccessException)
        {
            throw new IOException("The exclusions cannot be read.", error);
        }

        // Leaving out a broken entry could later delete what the user wanted to keep.
        return
        [
            .. (entries ?? throw Broken())
                .Select(entry => entry is null ? throw Broken() : Restore(entry) ?? throw Broken()),
        ];

        static IOException Broken() => new("The exclusions contain an invalid entry.");
    }

    /// <exception cref="IOException">The file cannot be written. The old one stays as it was.</exception>
    public void Save(IEnumerable<Exclusion> exclusions)
    {
        ArgumentNullException.ThrowIfNull(exclusions);
        var entries = exclusions.Select(exclusion => (Entry?)new Entry(exclusion.Kind, exclusion.Value)).ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var newFile = _path + ".new";
            File.WriteAllBytes(newFile, JsonSerializer.SerializeToUtf8Bytes(entries, ExclusionJson.Default.ListEntry));
#pragma warning disable RS0030 // The program's own file. This way, it is never half written.
            File.Move(newFile, _path, overwrite: true);
#pragma warning restore RS0030
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException("The exclusions cannot be saved.", error);
        }
    }

    // Names from the disk or a browser may be unusual, so they must not be changed or refused here.
    private static Exclusion? Restore(Entry entry) => entry switch
    {
        { Value: null } => null,
        { Kind: ExclusionKind.Site } => Exclusion.ForSite(entry.Value),
        { Kind: ExclusionKind.File, Value.Length: > 0 } => Exclusion.ForFile(entry.Value),
        _ => Exclusion.TryCreate(entry.Kind, entry.Value),
    };

    internal sealed record Entry(
        [property: JsonConverter(typeof(JsonStringEnumConverter<ExclusionKind>))] ExclusionKind Kind, string Value);
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<ExclusionStore.Entry>))]
internal sealed partial class ExclusionJson : JsonSerializerContext;
