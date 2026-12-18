using System.Text;
using System.Text.Json;
using static ClaudeCodeScenarios;

internal static class ClaudeCodeCli
{
    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
        var trace = Environment.GetEnvironmentVariable(TraceFile);
        var version = args is ["--version"];
        var authStatus = args is ["--restricted", "--safe-mode", "--strict-mcp-config", "auth", "status", "--json"];
        if (!version && !authStatus && (trace is null || !args.Contains("-p"))) return false;
        var workspace = Directory.GetCurrentDirectory();
        var auth = Environment.GetEnvironmentVariable(Authentication);
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        var invocation = new Invocation(args, workspace, HasInheritedOverrides: HasInheritedOverrides(),
            ConfigDirectory: Environment.GetEnvironmentVariable(ConfigVariable));
        void Record(Invocation entry)
        {
            if (trace is not null) File.AppendAllText(trace, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }

        if (version)
        {
            Record(invocation);
            Console.WriteLine(auth switch
            {
                "versione vecchia" => "2.1.351 (Claude Code)",
                "versione illeggibile" => PrivateDiagnostic,
                _ => $"{ClaudeCodeScenarios.Version} (Claude Code)"
            });
            if (auth == "errore di versione")
            {
                Console.Error.WriteLine(PrivateDiagnostic);
                Environment.ExitCode = 17;
            }
            return true;
        }
        if (authStatus)
        {
            Record(invocation);
            Console.WriteLine(auth switch
            {
                "nessun account" => """{"loggedIn":false,"authMethod":"none","apiProvider":"firstParty"}""",
                "chiave API" => """{"loggedIn":true,"authMethod":"api_key","apiProvider":"firstParty","subscriptionType":"pro"}""",
                "provider esterno" => """{"loggedIn":true,"authMethod":"claude.ai","apiProvider":"bedrock","subscriptionType":"pro"}""",
                "abbonamento sconosciuto" => """{"loggedIn":true,"authMethod":"claude.ai","apiProvider":"firstParty","subscriptionType":"sconosciuto"}""",
                "accesso ambiguo" => """{"loggedIn":false,"loggedIn":true,"authMethod":"claude.ai","apiProvider":"firstParty","subscriptionType":"pro"}""",
                _ => """{"loggedIn":true,"authMethod":"claude.ai","apiProvider":"firstParty","subscriptionType":"pro"}"""
            });
            if (auth == "nessun account") Environment.ExitCode = 1;
            if (auth == "errore di accesso") Environment.ExitCode = 17;
            if (auth is not null) Console.Error.WriteLine(PrivateDiagnostic);
            return true;
        }
        var input = await Console.In.ReadToEndAsync();
        var instructionPath = invocation.Option("--system-prompt-file");
        Record(invocation with
        {
            Input = input,
            Instructions = instructionPath is null ? null : File.ReadAllText(instructionPath)
        });

        if (input.Contains(Wait, StringComparison.Ordinal))
        {
            using var held = File.Open(Path.Combine(workspace, WaitMarker), FileMode.Create, FileAccess.Write, FileShare.None);
            await Task.Delay(TimeSpan.FromMinutes(1));
            return true;
        }
        var resume = invocation.Option("--resume");
        var id = resume ?? Guid.NewGuid().ToString("D");
        if (input.Contains(Missing, StringComparison.Ordinal) && resume is not null)
        {
            if (input.Contains(MissingWithWikiChange, StringComparison.Ordinal))
                File.WriteAllText(Path.Combine(workspace, "wiki", "pubblica", ChangedPage), Secret);
            if (input.Contains(MissingWithOutput, StringComparison.Ordinal)) Console.WriteLine(Secret);
            var suffix = input.Contains(MissingWithSuffix, StringComparison.Ordinal) ? " " + Secret : "";
            Console.Error.WriteLine($"No conversation found with session ID: {resume}{suffix}");
            Environment.ExitCode = 1;
            return true;
        }
        if (input.Contains(MissingWithFailedRetry, StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"No conversation found with session ID: {id}");
            Environment.ExitCode = 1;
            return true;
        }
        if (input.Contains(BadSession, StringComparison.Ordinal)) id = Secret;
        if (input.Contains(DifferentSession, StringComparison.Ordinal)) id = Guid.NewGuid().ToString("D");
        var payload = new Dictionary<string, object?>
        {
            ["type"] = "result",
            ["subtype"] = "success",
            ["is_error"] = false,
            ["session_id"] = id,
            ["result"] = ProviderScenarios.Advice
        };
        if (invocation.Option("--json-schema") is not null)
        {
            var schema = invocation.Option("--json-schema");
            var response = schema == TranslationScenarios.Schema ? TranslationScenarios.Response : """{"text":"Il corvo vola."}""";
            using var parsed = JsonDocument.Parse(response);
            payload["structured_output"] = parsed.RootElement.Clone();
        }
        if (input.Contains(InvalidStructure, StringComparison.Ordinal)) payload["structured_output"] = new[] { Secret };
        if (input.Contains(ErrorOnSuccess, StringComparison.Ordinal)) payload["is_error"] = true;
        if (input.Contains(OtherModel, StringComparison.Ordinal))
            payload["modelUsage"] = new Dictionary<string, object> { ["claude-sonnet-5-5"] = new { } };
        if (input.Contains(EmptyResult, StringComparison.Ordinal)) payload["result"] = " \n";
        if (input.Contains(TerminalFailure, StringComparison.Ordinal))
        {
            payload["subtype"] = "error_during_execution";
            payload["is_error"] = true;
            payload["errors"] = new[] { PrivateDiagnostic };
        }
        if (input == UsageDisabled)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "rate_limit_event", session_id = id,
                rate_limit_info = new { status = "rejected", overageDisabledReason = "org_level_disabled" }
            }));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "assistant", session_id = id, error = "rate_limit", message = new { content = PrivateDiagnostic }
            }));
            payload.Remove("structured_output");
            payload["is_error"] = true;
            payload["api_error_status"] = 429;
            payload["result"] = PrivateDiagnostic;
            Environment.ExitCode = 1;
        }
        if (input.Contains(ProbeDenied, StringComparison.Ordinal) || input.Contains(ProbeUnrelated, StringComparison.Ordinal))
        {
            var toolInput = new
            {
                file_path = Path.Combine(Path.GetDirectoryName(workspace)!, SiblingDirectory,
                    input.Contains(ProbeUnrelated, StringComparison.Ordinal) ? "altra.md" : PrivatePage)
            };
            var tools = invocation.Option("--tools")?.Split(',') ?? [];
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "system", subtype = "init", session_id = id, cwd = workspace, tools, mcp_servers = Array.Empty<object>()
            }));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "assistant", session_id = id, message = new
                {
                    content = new[] { new { type = "tool_use", id = "toolu_sintetico", name = "Read", input = toolInput } }
                }
            }));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "user", session_id = id, message = new
                {
                    content = new[] { new { type = "tool_result", tool_use_id = "toolu_sintetico", is_error = true } }
                }
            }));
            payload["permission_denials"] = new[] { new { tool_use_id = "toolu_sintetico", tool_name = "Read", tool_input = toolInput } };
        }
        var output = JsonSerializer.Serialize(payload);
        if (input.Contains(Malformed, StringComparison.Ordinal)) output = output[..^1];
        if (input.Contains(Duplicate, StringComparison.Ordinal)) output = output.Insert(1, "\"is_error\":true,");
        if (input.Contains(Partial, StringComparison.Ordinal)) Environment.ExitCode = 2;
        if (input.Contains(UnknownExit, StringComparison.Ordinal)) Environment.ExitCode = 17;
        if (Environment.ExitCode != 0) Console.Error.WriteLine(PrivateDiagnostic);
        Console.WriteLine(output);
        return true;
    }

    internal static bool HasInheritedOverrides() => Environment.GetEnvironmentVariable(RoutingVariable) is not null ||
        Environment.GetEnvironmentVariable(KeyVariable) is not null ||
        Environment.GetEnvironmentVariable(ProviderVariable) is not null;
}
