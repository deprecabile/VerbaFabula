using System.Buffers;
using System.Text;
using System.Text.Json;

namespace VerbaFabula.Core;

internal sealed class FileContent(Action<Stream> write, Func<int>? byteCount = null)
{
    private const int BufferSize = 8192;
    private const string TempPrefix = ".contenuto-";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static FileContent Text(string value) =>
        new(stream =>
        {
            var encoder = Utf8.GetEncoder();
            ReadOnlySpan<char> remaining = value;
            Span<byte> bytes = stackalloc byte[BufferSize];
            while (!remaining.IsEmpty)
            {
                encoder.Convert(remaining, bytes, flush: true, out int charsUsed, out int bytesUsed, out _);
                stream.Write(bytes[..bytesUsed]);
                remaining = remaining[charsUsed..];
            }
        }, () => Utf8.GetByteCount(value));

    internal static FileContent Json<T>(T value, JsonSerializerOptions options) =>
        new(stream => JsonSerializer.Serialize(stream, value, options));

    internal static FileContent Read(string path) => new(stream =>
    {
        using var source = OpenRead(path);
        source.CopyTo(stream, BufferSize);
    });

    internal static FileStream OpenRead(string path) =>
        TryOpenRead(path) ?? throw new FileNotFoundException("File richiesto assente.", path);

    internal bool Matches(string path)
    {
        using var existing = TryOpenRead(path);
        if (existing is null || (byteCount is not null && byteCount() != existing.Length))
            return false;

        using var comparison = new ComparisonStream(existing);
        try
        {
            write(comparison);
            return existing.Position == existing.Length;
        }
        catch (DifferentContentException)
        {
            return false;
        }
    }

    internal void WriteNew(string path, bool durable = false)
    {
        path = Path.GetFullPath(path);
        PrepareParent(path);
        WriteNewFile(path, durable);
    }

    internal static bool IsReplacementTemp(string name) =>
        name.StartsWith(TempPrefix, StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal) &&
        Guid.TryParseExact(name.AsSpan(TempPrefix.Length, name.Length - TempPrefix.Length - 4), "N", out _);

    internal void Replace(string path, string? temporaryDirectory = null, Action<string>? beforeReplace = null)
    {
        path = Path.GetFullPath(path);
        var parent = PrepareParent(path);
        var temporary = temporaryDirectory is null
            ? Path.Combine(parent, $"{TempPrefix}{Guid.NewGuid():N}.tmp")
            : Path.Combine(temporaryDirectory, Guid.NewGuid().ToString("N"));
        PrepareParent(temporary);
        WriteNewFile(temporary, durable: temporaryDirectory is not null);
        try
        {
            using (TryOpenRead(path)) { }
            beforeReplace?.Invoke(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static string PrepareParent(string path)
    {
        SettingPackage.RejectLink(path);
        var parent = Path.GetDirectoryName(path) ?? throw new InvalidDataException("Percorso di file non valido.");
        Directory.CreateDirectory(parent);
        return parent;
    }

    private void WriteNewFile(string path, bool durable)
    {
        bool created = false;
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created = true;
            write(stream);
            stream.Flush(flushToDisk: durable);
        }
        catch
        {
            if (created) File.Delete(path);
            throw;
        }
    }

    private static FileStream? TryOpenRead(string path)
    {
        SettingPackage.RejectLink(path);
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.Directory))
                throw new InvalidDataException("È richiesto un file ordinario.");

            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                BufferSize, FileOptions.SequentialScan);
            try
            {
                CampaignWiki.RequireSingleLink(stream, "È richiesto un file senza collegamenti fisici.");
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private sealed class DifferentContentException : IOException
    {
    }

    // Let the same serializer write to disk or compare directly against the open file.
    private sealed class ComparisonStream(FileStream existing) : Stream
    {
        private readonly byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);

        public override void Write(ReadOnlySpan<byte> expected)
        {
            while (!expected.IsEmpty)
            {
                var segment = expected[..Math.Min(expected.Length, BufferSize)];
                int count = existing.Read(buffer.AsSpan(0, segment.Length));
                if (count == 0 || !segment[..count].SequenceEqual(buffer.AsSpan(0, count)))
                    throw new DifferentContentException();
                expected = expected[count..];
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Flush() { }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            base.Dispose(disposing);
        }
    }
}
