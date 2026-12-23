using System.Runtime.InteropServices;

namespace CleanerChan.Core.Tests;

/// <summary>A writable SQLite database, using the same library of Windows as the product.</summary>
internal sealed partial class TestDatabase : IDisposable
{
    private readonly nint _database;

    public TestDatabase(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Check(Open(path, out _database));
    }

    /// <summary>Creates a database, runs the SQL and closes it.</summary>
    public static void Create(string path, string sql)
    {
        using var database = new TestDatabase(path);
        database.Execute(sql);
    }

    public void Execute(string sql) => Check(Execute(_database, sql, 0, 0, 0));

    public void Dispose() => Check(Close(_database));

    private static void Check(int result)
    {
        if (result != 0)
        {
            throw new InvalidOperationException($"SQLite error {result}.");
        }
    }

    [LibraryImport("winsqlite3.dll", EntryPoint = "sqlite3_open", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Open(string path, out nint database);

    [LibraryImport("winsqlite3.dll", EntryPoint = "sqlite3_exec", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Execute(nint database, string sql, nint callback, nint argument, nint error);

    [LibraryImport("winsqlite3.dll", EntryPoint = "sqlite3_close")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Close(nint database);
}
