using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace VerbaFabula.Core;

public static class CampaignWiki
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex DeviceName = new(
        @"\A(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyDictionary<string, string> Read(string root)
    {
        var pages = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        SettingPackage.RejectLink(root);
        pending.Push(root);
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("La wiki contiene un collegamento su disco.");
                var name = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                var isDirectory = entry.Attributes.HasFlag(FileAttributes.Directory);
                ValidateName(name, isDirectory);
                if (!names.Add(name))
                    throw new InvalidDataException("Nomi duplicati nella wiki.");
                if (isDirectory)
                    pending.Push(entry.FullName);
                else
                    pages.Add(name, ReadPage(entry.FullName));
            }
        }
        RequireIndexes(pages, publicOnly: false);
        return pages;
    }

    // Both destinations (a new revision and a role's disposable workspace) start empty.
    public static void Write(string root, IReadOnlyDictionary<string, string> pages, bool publicOnly = false, bool durable = false)
    {
        RequireIndexes(pages, publicOnly);
        SettingPackage.RejectLink(root);
        Directory.CreateDirectory(root);
        if (Directory.EnumerateFileSystemEntries(root).Any())
            throw new InvalidDataException("La cartella di destinazione della wiki deve essere vuota.");
        foreach (var (name, content) in pages)
        {
            if (publicOnly && !name.StartsWith("pubblica/", StringComparison.Ordinal)) continue;
            ValidatePagePath(name);
            ValidateText(content);
            var file = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream, Utf8);
            writer.Write(content);
            if (durable)
            {
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
        }
    }

    private static void RequireIndexes(IReadOnlyDictionary<string, string> pages, bool publicOnly)
    {
        if (!pages.ContainsKey("pubblica/indice.md") || (!publicOnly && !pages.ContainsKey("privata/indice.md")))
            throw new InvalidDataException("La wiki deve conservare i propri indici.");
    }

    public static void ValidatePagePath(string name) => ValidateName(name, isDirectory: false);

    private static void ValidateName(string name, bool isDirectory)
    {
        var parts = name.Split('/');
        if (parts[0] is not ("pubblica" or "privata") ||
            (!isDirectory && (parts.Length < 2 || !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase))) ||
            parts.Any(s => s.Length == 0 || s is "." or ".." || s.EndsWith('.') || s.EndsWith(' ') ||
                s.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c)) || DeviceName.IsMatch(s)))
            throw new InvalidDataException("La wiki ammette pagine Markdown solo nelle sezioni pubblica e privata.");
    }

    private static void ValidateText(string text)
    {
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw new InvalidDataException("Una pagina della wiki contiene dati binari.");
    }

    private static string ReadPage(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        // A Windows hard link looks like an ordinary file. Check the same handle we read.
        if (OperatingSystem.IsWindows() &&
            (!GetFileInformationByHandleEx(stream.SafeFileHandle, 1, out var info, (uint)Marshal.SizeOf<FileStandardInfo>())
             || info.NumberOfLinks != 1))
            throw new InvalidDataException("La wiki richiede pagine ordinarie senza collegamenti fisici.");
        using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: false);
        try
        {
            var content = reader.ReadToEnd();
            if (content.StartsWith('\uFEFF')) content = content[1..];
            ValidateText(content);
            return content;
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("Una pagina della wiki non è testo UTF-8.", error);
        }
    }

    // FILE_STANDARD_INFO, returned by GetFileInformationByHandleEx(FileStandardInfo = 1).
    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
        out FileStandardInfo info, uint size);
}
