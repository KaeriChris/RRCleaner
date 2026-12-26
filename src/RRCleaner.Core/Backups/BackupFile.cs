using System.IO.Compression;
using System.Security.Cryptography;
using RRCleaner.Core.Browsers;

namespace RRCleaner.Core.Backups;

/// <summary>What a backup contains.</summary>
/// <param name="CreatedAt">In UTC.</param>
/// <param name="BrowserVersion">The version that used the data last, or null if unknown.</param>
/// <param name="SizeInBytes">Of all files together, before compression.</param>
public sealed record BackupInfo(
    Browser Browser, DateTime CreatedAt, Version? BrowserVersion, int FileCount, long SizeInBytes);

/// <summary>Writes the content of a folder into a stream, one item after the other, compressed and encrypted.</summary>
/// <remarks>
/// The file starts with <see cref="Start"/>, the length of the encrypted key and that key. Everything after it is
/// encrypted: the information, then the items in the order of a walk through the folders.
/// </remarks>
internal sealed class BackupWriter : IDisposable
{
    private readonly EncryptedWriter _encrypted;
    private readonly DeflateStream _compressed;
    private readonly BinaryWriter _writer;

    /// <summary>The text ends with the version of the format.</summary>
    public static ReadOnlySpan<byte> Start => "RRCleaner-Backup-1\n"u8;

    public BackupWriter(Stream destination, BackupInfo info)
    {
        var key = RandomNumberGenerator.GetBytes(BlockCipher.KeySize);
        var protectedKey = UserKey.Protect(key);
        destination.Write(Start);
        Span<byte> length = [(byte)protectedKey.Length, (byte)(protectedKey.Length >> 8)];
        destination.Write(length);
        destination.Write(protectedKey);

        _encrypted = new EncryptedWriter(destination, key);
        CryptographicOperations.ZeroMemory(key);
        _compressed = new DeflateStream(_encrypted, CompressionLevel.Fastest, leaveOpen: true);
        _writer = new BinaryWriter(_compressed);
        _writer.Write(info.Browser.ToString());
        _writer.Write(info.CreatedAt.Ticks);
        _writer.Write(info.BrowserVersion?.ToString() ?? "");
        _writer.Write(info.FileCount);
        _writer.Write(info.SizeInBytes);
    }

    public void EnterFolder(string name)
    {
        _writer.Write((byte)BackupItemKind.Folder);
        _writer.Write(name);
    }

    public void LeaveFolder() => _writer.Write((byte)BackupItemKind.EndOfFolder);

    /// <summary>The caller then has to write exactly as many bytes as given here into the result.</summary>
    public Stream StartFile(string name, long lastWriteTime, long size)
    {
        _writer.Write((byte)BackupItemKind.File);
        _writer.Write(name);
        _writer.Write(lastWriteTime);
        _writer.Write(size);
        _writer.Flush();
        return _compressed;
    }

    /// <summary>Must be the last call. Without it, the backup counts as incomplete.</summary>
    public void Finish()
    {
        _writer.Write((byte)BackupItemKind.EndOfFolder);
        _writer.Dispose();
        _encrypted.Finish();
    }

    public void Dispose()
    {
        _writer.Dispose();
        _encrypted.Dispose();
    }
}

internal enum BackupItemKind : byte
{
    /// <summary>Also ends the whole backup.</summary>
    EndOfFolder,
    Folder,
    File,
}

/// <summary>Gets the items of a backup. After a folder come its items, then its end.</summary>
internal interface IBackupVisitor
{
    void EnterFolder(string name);

    void LeaveFolder();

    /// <summary>Has to read the whole content.</summary>
    void AddFile(string name, long lastWriteTime, long size, Stream content);
}

/// <summary>Reads what <see cref="BackupWriter"/> has written.</summary>
/// <remarks>All methods throw a <see cref="BackupException"/> if the backup cannot be used.</remarks>
internal sealed class BackupReader : IDisposable
{
    private readonly EncryptedReader _encrypted;
    private readonly DeflateStream _compressed;
    private readonly BinaryReader _reader;

    public BackupReader(Stream source)
    {
        var start = new byte[BackupWriter.Start.Length + 2];
        if (source.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length
            || !start.AsSpan().StartsWith(BackupWriter.Start))
        {
            throw new BackupException(BackupProblem.UnknownFormat);
        }

        var protectedKey = new byte[start[^2] | (start[^1] << 8)];
        if (source.ReadAtLeast(protectedKey, protectedKey.Length, throwOnEndOfStream: false) < protectedKey.Length)
        {
            throw new BackupException(BackupProblem.Damaged);
        }

        byte[] key;
        try
        {
            key = UserKey.Unprotect(protectedKey);
        }
        catch (CryptographicException error)
        {
            throw new BackupException(BackupProblem.OtherUser, error);
        }

        if (key.Length != BlockCipher.KeySize)
        {
            throw new BackupException(BackupProblem.Damaged);
        }

        _encrypted = new EncryptedReader(source, key);
        CryptographicOperations.ZeroMemory(key);
        _compressed = new DeflateStream(_encrypted, CompressionMode.Decompress, leaveOpen: true);
        _reader = new BinaryReader(_compressed);
        try
        {
            Info = Check(ReadInfo);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public BackupInfo Info { get; }

    /// <summary>
    /// Goes through the whole backup. It is only known to be complete and unchanged when this method returns.
    /// </summary>
    public void Visit(IBackupVisitor visitor) => Check(() =>
    {
        var depth = 0;
        var files = 0;
        var bytes = 0L;
        while (true)
        {
            switch ((BackupItemKind)_reader.ReadByte())
            {
                case BackupItemKind.EndOfFolder when depth == 0:
                    // Reading on to the end checks the last block too.
                    return files == Info.FileCount && bytes == Info.SizeInBytes
                        && _compressed.ReadByte() < 0 && _encrypted.ReadByte() < 0
                            ? true
                            : throw new InvalidDataException("The content does not fit the information.");
                case BackupItemKind.EndOfFolder:
                    depth--;
                    visitor.LeaveFolder();
                    break;
                case BackupItemKind.Folder:
                    depth++;
                    visitor.EnterFolder(_reader.ReadString());
                    break;
                case BackupItemKind.File:
                    var name = _reader.ReadString();
                    var time = _reader.ReadInt64();
                    var size = _reader.ReadInt64();
                    files++;
                    bytes += size;
                    visitor.AddFile(name, time, size, _compressed);
                    break;
                default:
                    throw new InvalidDataException("Unknown kind of item.");
            }
        }
    });

    public void Dispose()
    {
        _reader.Dispose();
        _encrypted.Dispose();
    }

    private static T Check<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or FormatException)
        {
            throw new BackupException(BackupProblem.Damaged, error);
        }
    }

    private BackupInfo ReadInfo()
    {
        var browser = _reader.ReadString();
        var time = new DateTime(_reader.ReadInt64(), DateTimeKind.Utc);
        var version = _reader.ReadString();
        return new BackupInfo(
            Enum.TryParse<Browser>(browser, out var known) && Enum.IsDefined(known)
                ? known
                : throw new BackupException(BackupProblem.UnknownFormat),
            time,
            version.Length > 0 ? Version.Parse(version) : null,
            _reader.ReadInt32(),
            _reader.ReadInt64());
    }
}
