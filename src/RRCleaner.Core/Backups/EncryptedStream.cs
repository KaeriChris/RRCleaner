using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RRCleaner.Core.Backups;

/// <summary>
/// Encrypts everything written to it with AES-GCM, in blocks. A changed, exchanged or missing block is noticed when
/// reading. Only the last block is shorter than the others, and it exists even if it is empty.
/// </summary>
internal sealed class EncryptedWriter(Stream destination, byte[] key) : Stream
{
    private readonly BlockCipher _cipher = new(key);
    private readonly byte[] _block = new byte[BlockCipher.BlockSize];
    private int _length;
    private bool _isFinished;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var count = Math.Min(buffer.Length, _block.Length - _length);
            buffer[..count].CopyTo(_block.AsSpan(_length));
            buffer = buffer[count..];
            _length += count;
            if (_length == _block.Length)
            {
                WriteBlock(isLast: false);
            }
        }
    }

    /// <summary>Writes the last block. Without it, the result counts as incomplete.</summary>
    public void Finish()
    {
        if (!_isFinished)
        {
            _isFinished = true;
            WriteBlock(isLast: true);
        }
    }

    public override void Flush()
    {
        // Only full blocks can be written.
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cipher.Dispose();
            CryptographicOperations.ZeroMemory(_block);
        }

        base.Dispose(disposing);
    }

    private void WriteBlock(bool isLast)
    {
        destination.Write(_cipher.Encrypt(_block.AsSpan(0, _length), isLast));
        _length = 0;
    }
}

/// <summary>Reads what <see cref="EncryptedWriter"/> has written. Returns nothing that was not checked.</summary>
internal sealed class EncryptedReader(Stream source, byte[] key) : Stream
{
    private readonly BlockCipher _cipher = new(key);
    private readonly byte[] _encrypted = new byte[BlockCipher.BlockSize + BlockCipher.TagSize];
    private readonly byte[] _block = new byte[BlockCipher.BlockSize];
    private int _position;
    private int _length;
    private bool _wasLast;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <exception cref="InvalidDataException">The data was changed or is incomplete.</exception>
    public override int Read(Span<byte> buffer)
    {
        while (_position == _length && !_wasLast)
        {
            var size = source.ReadAtLeast(_encrypted, _encrypted.Length, throwOnEndOfStream: false);
            _wasLast = size < _encrypted.Length;
            _length = _cipher.Decrypt(_encrypted.AsSpan(0, size), _wasLast, _block);
            _position = 0;
        }

        var count = Math.Min(buffer.Length, _length - _position);
        _block.AsSpan(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override void Flush()
    {
    }

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cipher.Dispose();
            CryptographicOperations.ZeroMemory(_block);
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// Each block has a number of its own and a mark for the last one, both in the nonce. The key must be a new one for
/// every backup, because a nonce must never be used twice with the same key.
/// </summary>
internal sealed class BlockCipher(byte[] key) : IDisposable
{
    public const int KeySize = 32;
    public const int BlockSize = 1 << 20;
    public const int TagSize = 16;

    private readonly AesGcm _aes = new(key, TagSize);
    private readonly byte[] _result = new byte[BlockSize + TagSize];
    private long _number;

    /// <summary>The result is only valid until the next call.</summary>
    public ReadOnlySpan<byte> Encrypt(ReadOnlySpan<byte> block, bool isLast)
    {
        var result = _result.AsSpan(0, block.Length + TagSize);
        Span<byte> nonce = stackalloc byte[12];
        SetNextNonce(nonce, isLast);
        _aes.Encrypt(nonce, block, result[..block.Length], result[block.Length..]);
        return result;
    }

    /// <returns>The length of the content.</returns>
    /// <exception cref="InvalidDataException">The block was changed or is not the expected one.</exception>
    public int Decrypt(ReadOnlySpan<byte> data, bool isLast, Span<byte> block)
    {
        var length = data.Length - TagSize;
        if (length < 0)
        {
            throw new InvalidDataException("The last block is missing.");
        }

        Span<byte> nonce = stackalloc byte[12];
        SetNextNonce(nonce, isLast);
        try
        {
            _aes.Decrypt(nonce, data[..length], data[length..], block[..length]);
            return length;
        }
        catch (AuthenticationTagMismatchException error)
        {
            throw new InvalidDataException("A block was changed.", error);
        }
    }

    public void Dispose() => _aes.Dispose();

    private void SetNextNonce(Span<byte> nonce, bool isLast)
    {
        nonce.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(nonce, _number++);
        nonce[^1] = isLast ? (byte)1 : (byte)0;
    }
}
