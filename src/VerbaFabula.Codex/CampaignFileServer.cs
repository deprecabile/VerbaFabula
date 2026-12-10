using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

// Each CLI invocation opens its own stdio MCP server over a materialized role view.
// The only mutations the server exposes are Markdown page operations inside its wiki.
public sealed class CampaignFileServer
{
    private readonly string root;
    private readonly bool canWrite;
    private readonly bool isAuthor;
    private readonly bool isCurator;
    private readonly HashSet<string> pagesRead = new(StringComparer.OrdinalIgnoreCase);
    private string? selectedPremise;
    private const int ChunkSize = 12000;

    private CampaignFileServer(string root, AgentRole role)
    {
        this.root = Path.GetFullPath(root);
        canWrite = role is AgentRole.GameMaster or AgentRole.WikiCurator;
        isAuthor = role == AgentRole.Author;
        isCurator = role == AgentRole.WikiCurator;
    }

    public static bool TryRun(string[] args)
    {
        if (args is ["--campaign-files-current", var currentRole])
            args = ["--campaign-files", Environment.GetEnvironmentVariable(AntigravityAgentRunner.WorkspaceVariable) ?? "", currentRole];
        if (args is not ["--campaign-files", var directory, var roleName]) return false;
        if (!Enum.TryParse<AgentRole>(roleName, out var role) || !Enum.IsDefined(role)
            || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
            throw new InvalidDataException("Vista di campagna non disponibile.");
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        var server = new CampaignFileServer(directory, role);
        while (Console.ReadLine() is { } line)
        {
            var response = server.Respond(line);
            if (response is not null) Console.WriteLine(JsonSerializer.Serialize(response));
        }
        return true;
    }

    private object? Respond(string line)
    {
        using var request = JsonDocument.Parse(line);
        var message = request.RootElement;
        if (!message.TryGetProperty("id", out var requestId)) return null; // Notification.
        var id = requestId.Clone();
        var method = message.GetProperty("method").GetString();
        var args = message.TryGetProperty("params", out var parameters) ? parameters : default;
        object result;
        switch (method)
        {
            case "initialize":
                result = new
                {
                    protocolVersion = "2025-03-26",
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "campagna", version = "1" }
                };
                break;
            case "ping":
                result = new { };
                break;
            case "tools/list":
                result = new { tools = Catalog() };
                break;
            case "tools/call":
                try
                {
                    string output = Execute(args.GetProperty("name").GetString()!,
                        args.TryGetProperty("arguments", out var toolArgs) ? toolArgs : default);
                    result = ToolResult(output, false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                    or KeyNotFoundException or ArgumentException or InvalidOperationException or FormatException)
                {
                    // Platform exception messages can disclose the absolute staging path.
                    result = ToolResult("Operazione non disponibile. Controlla il percorso relativo, i permessi del ruolo e gli argomenti.", true);
                }
                break;
            default:
                return new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Unknown method" } };
        }
        return new { jsonrpc = "2.0", id, result };
    }

    private static object ToolResult(string text, bool isError) => new { content = new[] { new { type = "text", text } }, isError };

    private IEnumerable<object> Catalog()
    {
        static object Tool(string name, string description, object properties, string[] required, bool readOnly = true) =>
            new { name, description, inputSchema = new { type = "object", properties, required, additionalProperties = false },
                annotations = new { readOnlyHint = readOnly, openWorldHint = false } };
        var path = new { type = "string", description = "Percorso relativo alla vista di campagna, con separatore /." };
        var text = new { type = "string" };
        yield return Tool("list_files", "Elenca file e cartelle presenti. Ometti path per la radice.", new { path }, []);
        var offset = new { type = "integer", minimum = 0 };
        yield return Tool("read_file", "Legge testo UTF-8 a partire da line (1 per la prima riga). Per continuare mantieni line e usa l'offset restituito.",
            new { path, line = new { type = "integer", minimum = 1 }, offset }, ["path"]);
        yield return Tool("search_files", "Cerca testo nei documenti. Ogni risultato indica percorso, riga ed estratto. Usa offset per i risultati successivi.",
            new { query = text, path, offset }, ["query"]);
        if (isAuthor)
        {
            var premises = new { type = "array", items = text, minItems = 6, maxItems = 6 };
            yield return Tool("draw_premise", "Per il primo arco, estrae una delle sei premesse originali proposte dall'Autore. " +
                "Le chiamate successive restituiscono la stessa scelta.", new { premises }, ["premises"]);
        }
        if (canWrite)
        {
            yield return Tool("write_page", "Crea o sostituisce una pagina Markdown sotto wiki/pubblica o wiki/privata. Per aggiornare una pagina del protagonista leggila prima con read_file in questa richiesta. I registri sono di sola lettura.",
                new { path, text }, ["path", "text"], false);
            yield return Tool("remove_page", "Rimuove una pagina Markdown dopo averne riorganizzato i contenuti. Gli indici principali, i registri e le sezioni di base del protagonista sono permanenti.",
                new { path }, ["path"], false);
        }
    }

    private string Execute(string name, JsonElement args)
    {
        var path = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var pathValue)
            ? pathValue.GetString() : "";
        var full = Resolve(path ?? "");
        switch (name)
        {
            case "draw_premise" when isAuthor:
                // Keep just the selection, in memory for this invocation only.
                if (selectedPremise is not null) return selectedPremise;
                var ideas = args.GetProperty("premises").EnumerateArray().Select(p => p.GetString()?.Trim()).ToArray();
                if (ideas.Length != 6 || ideas.Any(string.IsNullOrWhiteSpace) ||
                    ideas.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ideas.Length)
                    throw new InvalidDataException();
                return selectedPremise = ideas[RandomNumberGenerator.GetInt32(ideas.Length)]!;
            case "list_files":
                return string.Join('\n', Children(full).Select(entry =>
                    Path.GetFileName(entry) + (Directory.Exists(entry) ? "/" : "")));
            case "read_file":
                var line = args.TryGetProperty("line", out var startLine) ? startLine.GetInt32() : 1;
                var offset = Offset(args);
                var chunk = ReadChunk(full, line, offset);
                if (canWrite && line == 1 && offset == 0) pagesRead.Add(full);
                return chunk;
            case "search_files":
                var query = args.GetProperty("query").GetString();
                ArgumentException.ThrowIfNullOrWhiteSpace(query);
                const int pageSize = 40;
                var skip = Offset(args);
                var matches = Search(full, query).Skip(skip).Take(pageSize + 1).ToList();
                if (matches.Count > pageSize) matches[pageSize] = $"[continua con offset={(long)skip + pageSize}]";
                return string.Join('\n', matches);
            case "write_page" or "remove_page" when canWrite:
                if (path is null || !path.StartsWith("wiki/", StringComparison.Ordinal))
                    throw new InvalidDataException();
                var page = path["wiki/".Length..];
                CampaignWiki.ValidatePagePath(page);
                if (CampaignWiki.IsRegister(page) || (CampaignWiki.IsCorrectionReport(page) && !isCurator))
                    throw new InvalidDataException();
                if (page.StartsWith(ProtagonistWiki.Prefix, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(full) && !pagesRead.Contains(full))
                    throw new InvalidDataException();
                if (name == "remove_page")
                {
                    if (ProtagonistWiki.IsProtected(page) || CampaignWiki.IsCorrectionReport(page) ||
                        page.Equals("pubblica/indice.md", StringComparison.OrdinalIgnoreCase) ||
                        page.Equals("privata/indice.md", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                    File.Delete(full);
                }
                else
                {
                    var markdown = args.GetProperty("text").GetString();
                    ArgumentException.ThrowIfNullOrWhiteSpace(markdown);
                    CampaignWiki.ValidatePage(page, markdown);
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, markdown, new UTF8Encoding(false, true));
                }
                pagesRead.Remove(full);
                return "OK";
            default:
                throw new InvalidDataException();
        }
    }

    private static int Offset(JsonElement args)
    {
        int offset = args.TryGetProperty("offset", out var start) ? start.GetInt32() : 0;
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        return offset;
    }

    private static string ReadChunk(string path, int line, int offset)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(line, 1);
        using var reader = File.OpenText(path);
        for (int i = 1; i < line; i++)
            if (reader.ReadLine() == null) return "";
        var buffer = new char[ChunkSize];
        for (var remaining = offset; remaining > 0;)
        {
            int count = reader.ReadBlock(buffer, 0, Math.Min(remaining, buffer.Length));
            if (count == 0) return "";
            remaining -= count;
        }
        var length = reader.ReadBlock(buffer, 0, buffer.Length);
        var chunk = new string(buffer, 0, length);
        return reader.Peek() == -1 ? chunk : chunk + $"\n[continua con line={line}, offset={(long)offset + length}]";
    }

    private string Resolve(string relative)
    {
        var full = root;
        if (relative is "" or ".") return full;
        foreach (var component in relative.Split('/'))
        {
            if (string.IsNullOrWhiteSpace(component) || component is "." or ".." || component.EndsWith('.')
                || component.EndsWith(' ') || component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || component.Contains('\\') || component.Contains(':') || Path.GetFileName(component) != component
                || IsWindowsDevice(component))
                throw new InvalidDataException();
            full = Path.Combine(full, component);
            RejectLink(full);
        }
        return full;
    }

    private static bool IsWindowsDevice(string component)
    {
        var stem = component.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "0123456789¹²³".Contains(stem[3]));
    }

    private static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget != null || (Path.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)))
            throw new InvalidDataException();
    }

    private static IEnumerable<string> Children(string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
        {
            RejectLink(entry);
            yield return entry;
        }
    }

    private IEnumerable<string> Search(string path, string query)
    {
        if (Directory.Exists(path))
        {
            foreach (var entry in Children(path))
            foreach (var match in Search(entry, query))
                yield return match;
            yield break;
        }
        var lineNumber = 0;
        foreach (var line in File.ReadLines(path))
        {
            lineNumber++;
            var index = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            var begin = Math.Max(0, index - 60);
            yield return $"{Path.GetRelativePath(root, path).Replace('\\', '/')}:{lineNumber}: " +
                line.Substring(begin, Math.Min(240, line.Length - begin));
        }
    }
}
