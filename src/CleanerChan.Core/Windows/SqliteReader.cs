using System.Runtime.InteropServices;

namespace CleanerChan.Core.Windows;

/// <summary>Reads from SQLite databases with the SQLite library that is part of Windows.</summary>
internal static partial class SqliteReader
{
    private const string Library = "winsqlite3.dll";
    private const int Ok = 0;
    private const int Row = 100;
    private const int Done = 101;
    private const int OpenReadOnly = 0x1;
    private const int OpenUri = 0x40;

    /// <summary>
    /// Returns the first column of all rows, with an empty text for NULL.
    /// The database is opened as immutable: SQLite sets no locks and creates no files next to it, but it also ignores
    /// a journal. The caller must make sure that there is none and that nobody changes the database meanwhile.
    /// </summary>
    /// <exception cref="IOException">The database cannot be opened or read, or the query does not fit it.</exception>
    public static List<string> ReadTexts(string path, string query)
    {
        nint database = 0;
        nint statement = 0;
        try
        {
            // Escaping keeps characters such as '?' and '#' in a folder name from ending the path.
            var uri = $"file:///{Uri.EscapeDataString(path)}?immutable=1";
            Check(Open(uri, out database, OpenReadOnly | OpenUri, 0));
            Check(Prepare(database, query, -1, out statement, 0));

            var texts = new List<string>();
            int result;
            while ((result = Step(statement)) == Row)
            {
                texts.Add(Marshal.PtrToStringUTF8(ColumnText(statement, 0)) ?? "");
            }

            return result == Done ? texts : throw Error(result);
        }
        finally
        {
            // Both accept 0. SQLite may hand out a database even if opening it failed.
            _ = FinalizeStatement(statement);
            _ = Close(database);
        }
    }

    private static void Check(int result)
    {
        if (result != Ok)
        {
            throw Error(result);
        }
    }

    // SQLite's own message is left out, because it could quote content of the database.
    private static IOException Error(int result) => new($"SQLite error {result}.");

    [LibraryImport(Library, EntryPoint = "sqlite3_open_v2", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Open(string uri, out nint database, int flags, nint vfs);

    [LibraryImport(Library, EntryPoint = "sqlite3_prepare_v2", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Prepare(nint database, string query, int length, out nint statement, nint tail);

    [LibraryImport(Library, EntryPoint = "sqlite3_step")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Step(nint statement);

    [LibraryImport(Library, EntryPoint = "sqlite3_column_text")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ColumnText(nint statement, int column);

    [LibraryImport(Library, EntryPoint = "sqlite3_finalize")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int FinalizeStatement(nint statement);

    [LibraryImport(Library, EntryPoint = "sqlite3_close")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Close(nint database);
}
