using System.Runtime.InteropServices;

namespace RRCleaner.Core.Windows;

/// <summary>
/// An open SQLite database, using the SQLite library that is part of Windows.
/// All methods throw a <see cref="SqliteException"/> on failure.
/// </summary>
internal sealed partial class SqliteDatabase : IDisposable
{
    private const string Library = "winsqlite3.dll";
    private const int Ok = 0;
    private const int Row = 100;
    private const int Done = 101;
    private const int OpenReadOnly = 0x1;
    private const int OpenReadWrite = 0x2;
    private const int OpenUri = 0x40;
    private const nint Transient = -1; // SQLite makes its own copy of a parameter.

    private nint _database;

    private SqliteDatabase(string path, int flags)
    {
        var result = Open(path, out _database, flags, 0);
        if (result != Ok)
        {
            // SQLite may hand out a database even if opening it failed.
            Dispose();
            throw new SqliteException(result);
        }
    }

    /// <summary>
    /// Opens a database as immutable: SQLite sets no locks and creates no files next to it, but it also ignores
    /// a journal. The caller must make sure that there is none and that nobody changes the database meanwhile.
    /// </summary>
    // Escaping keeps characters such as '?' and '#' in a folder name from ending the path.
    public static SqliteDatabase OpenImmutable(string path) =>
        new($"file:///{Uri.EscapeDataString(path)}?immutable=1", OpenReadOnly | OpenUri);

    /// <summary>Opens an existing database for changes.</summary>
    public static SqliteDatabase OpenForChanges(string path) => new(path, OpenReadWrite);

    /// <summary>Returns the first column of all rows, with an empty text for NULL.</summary>
    public List<string> ReadTexts(string query)
    {
        var texts = new List<string>();
        Run(query, null, statement => texts.Add(Marshal.PtrToStringUTF8(ColumnText(statement, 0)) ?? ""));
        return texts;
    }

    /// <summary>Runs a single statement and ignores the rows it returns.</summary>
    /// <param name="parameter">Takes the place of "?1".</param>
    public void Execute(string sql, string? parameter = null) => Run(sql, parameter, _ => { });

    /// <summary>
    /// How many rows were inserted, changed or deleted since opening, also by triggers and foreign keys.
    /// </summary>
    public int CountChanges() => TotalChanges(_database);

    /// <summary>Takes back a transaction that is still open.</summary>
    public void Dispose()
    {
        // Accepts 0.
        _ = Close(_database);
        _database = 0;
    }

    private void Run(string sql, string? parameter, Action<nint> onRow)
    {
        nint statement = 0;
        try
        {
            Check(Prepare(_database, sql, -1, out statement, 0));
            if (parameter is not null)
            {
                Check(BindText(statement, 1, parameter, -1, Transient));
            }

            int result;
            while ((result = Step(statement)) == Row)
            {
                onRow(statement);
            }

            Check(result == Done ? Ok : result);
        }
        finally
        {
            // Accepts 0. Repeats an error of the last step, which is already known.
            _ = FinalizeStatement(statement);
        }
    }

    private static void Check(int result)
    {
        if (result != Ok)
        {
            throw new SqliteException(result);
        }
    }

    [LibraryImport(Library, EntryPoint = "sqlite3_open_v2", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Open(string path, out nint database, int flags, nint vfs);

    [LibraryImport(Library, EntryPoint = "sqlite3_prepare_v2", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Prepare(nint database, string sql, int length, out nint statement, nint tail);

    [LibraryImport(Library, EntryPoint = "sqlite3_bind_text", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int BindText(nint statement, int index, string text, int length, nint destructor);

    [LibraryImport(Library, EntryPoint = "sqlite3_step")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Step(nint statement);

    [LibraryImport(Library, EntryPoint = "sqlite3_column_text")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ColumnText(nint statement, int column);

    [LibraryImport(Library, EntryPoint = "sqlite3_total_changes")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int TotalChanges(nint database);

    [LibraryImport(Library, EntryPoint = "sqlite3_finalize")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int FinalizeStatement(nint statement);

    [LibraryImport(Library, EntryPoint = "sqlite3_close")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Close(nint database);
}

/// <summary>SQLite's own message is left out, because it could quote content of the database.</summary>
internal sealed class SqliteException(int code) : IOException($"SQLite error {code}.")
{
    /// <summary>True if another program has locked the database.</summary>
    public bool IsLocked => (code & 0xFF) is 5 or 6; // SQLITE_BUSY, SQLITE_LOCKED
}
