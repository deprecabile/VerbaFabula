using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

internal sealed class TranslationCache(string root, CampaignLanguage language)
{
    private const int Version = 2;
    private const string Manifest = ".translation-cache.json";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly string target = TranslationFolder.Name(language);
    private readonly string directory = Path.Combine(Path.GetFullPath(root), TranslationFolder.Name(language));

    private sealed record Entry(int Version, string Target, string SourceHash, Dictionary<string, string> Files);

    internal IReadOnlyDictionary<string, string>? Read(string? settingId, IReadOnlyDictionary<string, string> originals,
        Action<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? validate = null) =>
        Read(settingId, () => originals, validate);

    internal IReadOnlyDictionary<string, string>? Read(string? settingId,
        Func<IReadOnlyDictionary<string, string>> readOriginals,
        Action<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? validate = null)
    {
        try
        {
            var destination = Destination(settingId);
            var parent = Path.GetDirectoryName(destination)!;
            SettingPackage.RejectLink(parent);
            // The destination may be briefly absent inside a locked directory swap.
            if (!Directory.Exists(parent)) return null;
            var originals = readOriginals();
            var directories = ValidateNames(originals.Keys);
            var sourceHash = SourceHash(originals);
            return WithLock(destination, default, () => ReadTree(destination, originals, directories, sourceHash, validate));
        }
        catch (Exception error) when (Unavailable(error)) { return null; }
    }

    internal void Publish(string? settingId, IReadOnlyDictionary<string, string> originals,
        IReadOnlyDictionary<string, string> translated, CancellationToken ct,
        Action<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? validate = null)
    {
        ct.ThrowIfCancellationRequested();
        var destination = Destination(settingId);
        var directories = ValidateNames(originals.Keys);
        if (translated.Count != originals.Count || !originals.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(translated.Keys))
            throw Invalid();
        var sourceHash = SourceHash(originals);

        SettingPackage.RejectLink(destination);
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, $".translation-stage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        string? retired = null;
        bool published = false;
        try
        {
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in translated)
            {
                ct.ThrowIfCancellationRequested();
                FileContent.Text(value).WriteNew(Path.Combine(stage, name));
                hashes.Add(name, Hash(Utf8.GetBytes(value)));
            }
            FileContent.Json(new Entry(Version, target, sourceHash, hashes), Json).WriteNew(Path.Combine(stage, Manifest));
            published = WithLock(destination, ct, () =>
            {
                SettingPackage.RejectLink(destination);
                bool exists = Directory.Exists(destination);
                if (exists && !HasExactDirectoryName(parent, destination)) throw Invalid();
                // Another creator may have completed the same translation while we staged ours.
                if (ReadTree(destination, originals, directories, sourceHash, validate) is not null) return false;
                ct.ThrowIfCancellationRequested();
                if (exists)
                {
                    var backup = Path.Combine(parent, $".translation-retired-{Guid.NewGuid():N}");
                    Directory.Move(destination, backup);
                    retired = backup;
                }
                try { Directory.Move(stage, destination); }
                catch
                {
                    if (retired is not null) Directory.Move(retired, destination);
                    throw;
                }
                return true;
            });
        }
        finally
        {
            if (!published) TryDelete(stage);
            if (published && retired is not null) TryDelete(retired);
        }
    }

    private IReadOnlyDictionary<string, string>? ReadTree(string path, IReadOnlyDictionary<string, string> originals,
        HashSet<string> directories, string sourceHash,
        Action<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? validate)
    {
        try
        {
            SettingPackage.RejectLink(path);
            if (!HasExactDirectoryName(Path.GetDirectoryName(path)!, path)) return null;
            var manifest = Path.Combine(path, Manifest);
            using var stream = FileContent.OpenRead(manifest);
            if (stream.Length > 4096L + originals.Keys.Sum(name => name.Length * 6L + 128)) return null;
            var entry = JsonSerializer.Deserialize<Entry>(stream, Json);
            if (entry?.Version != Version || entry.Target != target || entry.SourceHash != sourceHash ||
                entry.Files is null || entry.Files.Count != originals.Count || !originals.Keys.All(entry.Files.ContainsKey))
                return null;

            var translated = new Dictionary<string, string>(StringComparer.Ordinal);
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new(path));
            while (pending.TryPop(out var folder))
            {
                foreach (var file in folder.EnumerateFileSystemInfos())
                {
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
                    var name = Path.GetRelativePath(path, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
                    if (file is DirectoryInfo subfolder)
                    {
                        if (!directories.Contains(name)) return null;
                        pending.Push(subfolder);
                    }
                    else if (name != Manifest)
                    {
                        if (!entry.Files.TryGetValue(name, out var hash)) return null;
                        using var source = FileContent.OpenRead(file.FullName);
                        if (source.Length > CampaignTranslator.MaxBytes(originals[name])) return null;
                        using var content = new MemoryStream();
                        source.CopyTo(content);
                        var bytes = content.GetBuffer().AsSpan(0, checked((int)content.Length));
                        if (Hash(bytes) != hash) return null;
                        translated.Add(name, Utf8.GetString(bytes));
                    }
                }
            }
            if (translated.Count != originals.Count) return null;
            validate?.Invoke(originals, translated);
            return translated;
        }
        catch (Exception error) when (Unavailable(error)) { return null; }
    }

    private static bool HasExactDirectoryName(string parent, string path) =>
        Directory.EnumerateDirectories(parent).Any(entry => string.Equals(entry, path,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    private string Destination(string? settingId)
    {
        if (settingId is null) return Path.Combine(directory, "sys_prompts");
        if (!SettingPackage.IsSafeSegment(settingId)) throw Invalid();
        return Path.Combine(directory, "scenario", settingId);
    }

    private static HashSet<string> ValidateNames(IEnumerable<string> names)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Manifest };
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (!name.Split('/').All(SettingPackage.IsSafeSegment) || !files.Add(name)) throw Invalid();
            for (int slash = name.IndexOf('/'); slash >= 0; slash = name.IndexOf('/', slash + 1))
                directories.Add(name[..slash]);
        }
        if (files.Count == 1 || directories.Any(folder => !files.Add(folder))) throw Invalid();
        return directories;
    }

    internal static string SourceHash(IReadOnlyDictionary<string, string> originals)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, text) in originals.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            Append(name);
            Append(text);
        }
        return Convert.ToHexString(hash.GetHashAndReset());

        void Append(string value)
        {
            var bytes = Utf8.GetBytes(value);
            Span<byte> size = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(size, bytes.Length);
            hash.AppendData(size);
            hash.AppendData(bytes);
        }
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // The files are prepared outside the lock. Readers see a complete directory before or after a replacement.
    private static T WithLock<T>(string path, CancellationToken ct, Func<T> action)
    {
        var name = OperatingSystem.IsWindows() ? @"Global\" : "";
        var key = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        using var mutex = new Mutex(false, name + "VerbaFabula.TranslationCache." + Hash(Utf8.GetBytes(key)));
        bool held = false;
        try
        {
            var elapsed = Stopwatch.StartNew();
            try
            {
                do
                {
                    ct.ThrowIfCancellationRequested();
                    held = mutex.WaitOne(100);
                } while (!held && elapsed.Elapsed < TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException();
            ct.ThrowIfCancellationRequested();
            return action();
        }
        finally
        {
            if (held) mutex.ReleaseMutex();
        }
    }

    private static void TryDelete(string path)
    {
        try { CampaignWorkspace.DeleteEntry(new DirectoryInfo(path)); }
        catch (Exception error) when (Unavailable(error)) { }
    }

    private static bool Unavailable(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidDataException or JsonException or DecoderFallbackException or EncoderFallbackException or
        WaitHandleCannotBeOpenedException;

    private static InvalidDataException Invalid() => AppMessage.Invalid("engine.translationInvalid");
}
