using System.IO.MemoryMappedFiles;
using IMGX.Core.Interfaces;

namespace IMGX.Binary;

public sealed class MemoryMappedBinaryDataSource : IBinaryDataSource
{
    private readonly FileStream _stream;
    private readonly MemoryMappedFile? _mmf;
    private readonly MemoryMappedViewAccessor? _accessor;
    private readonly object _lock = new();
    private bool _disposed;

    public string FilePath { get; }
    public long Length { get; }

    public MemoryMappedBinaryDataSource(string filePath)
    {
        FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        _stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 64 * 1024,
            FileOptions.RandomAccess);

        Length = _stream.Length;

        if (Length > 0)
        {
            _mmf = MemoryMappedFile.CreateFromFile(
                _stream,
                mapName: null,
                capacity: 0,
                MemoryMappedFileAccess.Read,
                HandleInheritability.None,
                leaveOpen: true);
            _accessor = _mmf.CreateViewAccessor(0, Length, MemoryMappedFileAccess.Read);
        }
    }

    public int Read(long offset, Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (offset < 0 || offset >= Length || destination.IsEmpty)
            return 0;

        var available = (int)Math.Min(destination.Length, Length - offset);
        if (_accessor is null)
            return 0;

        lock (_lock)
        {
            unsafe
            {
                byte* ptr = null;
                _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
                try
                {
                    if (ptr is null) return 0;
                    var src = new ReadOnlySpan<byte>(ptr + _accessor.PointerOffset + offset, available);
                    src.CopyTo(destination);
                    return available;
                }
                finally
                {
                    _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
                }
            }
        }
    }

    public byte[] ReadBytes(long offset, int count)
    {
        if (count <= 0 || offset < 0 || offset >= Length)
            return [];

        var toRead = (int)Math.Min(count, Length - offset);
        var buffer = new byte[toRead];
        var read = Read(offset, buffer);
        return read == toRead ? buffer : buffer[..read];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _accessor?.Dispose();
        _mmf?.Dispose();
        _stream.Dispose();
    }
}

public sealed class BinaryReaderFactory : IBinaryReaderFactory
{
    public IBinaryDataSource OpenReadOnly(string filePath) => new MemoryMappedBinaryDataSource(filePath);
}
