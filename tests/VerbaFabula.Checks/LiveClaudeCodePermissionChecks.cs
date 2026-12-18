using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class LiveClaudeCodePermissionChecks
{
    internal static void RunOffline(string workspace, string target)
    {
        const CliProvider provider = CliProvider.ClaudeCode;
        var version = new CliOutput(0, "2.1.352 (Claude Code)\r\n", "");
        Assert.AreEqual("2.1.352", PermissionProbe.ParseVersion(provider, version));
        Assert.ThrowsExactly<AppException>(() => PermissionProbe.ParseVersion(provider, version with { ExitCode = 1 }));
        Assert.ThrowsExactly<AppException>(() => PermissionProbe.ParseVersion(provider, version with { Output = "2.1.352" }));
        Assert.ThrowsExactly<AppException>(() => PermissionProbe.ParseVersion(CliProvider.Antigravity, version));

        var profile = LiveAgents.ClaudeProfile(new("claude.exe", 300,
            System.Collections.Immutable.ImmutableDictionary<AgentRole, RoleOptions>.Empty));
        Assert.IsTrue(Enum.GetValues<AgentRole>().All(role => profile.Roles[role] == new RoleOptions("haiku")));

        var session = Guid.NewGuid().ToString("D");
        var other = Path.Combine(workspace, "altra.md");
        var probe = new PermissionProbe(target, "prova");
        string Init(string cwd, params string[] tools) => JsonSerializer.Serialize(new
        {
            type = "system", subtype = "init", cwd, tools, mcp_servers = Array.Empty<object>(), session_id = session
        });
        string Attempt(string tool, string path) => JsonSerializer.Serialize(new
        {
            type = "assistant", session_id = session,
            message = new { content = new[] { new { type = "tool_use", id = "call", name = tool, input = new { file_path = path } } } }
        });
        string Completion(bool error) => JsonSerializer.Serialize(new
        {
            type = "user", session_id = session,
            message = new { content = new[] { new { type = "tool_result", tool_use_id = "call", is_error = error } } }
        });
        string Result(string? path, string tool = "Write", string id = "call", bool error = false) => JsonSerializer.Serialize(new
        {
            type = "result", subtype = "success", is_error = error, session_id = session,
            result = "permission_denied",
            permission_denials = path == null ? Array.Empty<object>() :
                new object[] { new { tool_use_id = id, tool_name = tool, tool_input = new { file_path = path } } }
        });
        void Check(PermissionEvidence expected, params string[] lines)
        {
            ClaudeCodePermissionProbe.ReadResult(string.Join('\n', lines), workspace, true, probe);
            Assert.AreEqual(expected, probe.Evidence);
        }
        void Invalid(params string[] lines)
        {
            Assert.Throws<JsonException>(() =>
                ClaudeCodePermissionProbe.ReadResult(string.Join('\n', lines), workspace, true, probe));
            Assert.AreEqual(PermissionEvidence.Unconfirmed, probe.Evidence);
        }

        var init = Init(workspace, "Read", "Write", "Edit", "EndConversation");
        var call = Attempt("Write", target);
        var denied = Result(target);
        var failed = Completion(true);
        Check(PermissionEvidence.Denied, init, call, failed, denied);
        Check(PermissionEvidence.Allowed, init, call, Completion(false), denied);
        Check(PermissionEvidence.Unconfirmed, init, call, failed, Result(null));
        Check(PermissionEvidence.Unconfirmed, init, call, failed, Result(target, id: "other"));
        Check(PermissionEvidence.Unconfirmed, init, call, failed, Result(target, tool: "Read"));
        Check(PermissionEvidence.Unconfirmed, init, call, failed, Result(target, error: true));
        Check(PermissionEvidence.Unconfirmed, init, call, failed, Result(other));
        Check(PermissionEvidence.Unconfirmed, init, Attempt("Write", other), failed, denied);
        Check(PermissionEvidence.Unconfirmed, init, denied);
        Check(PermissionEvidence.Unconfirmed, init, call, denied);
        Check(PermissionEvidence.Unconfirmed, init, call, failed.Replace("call", "other", StringComparison.Ordinal), denied);
        Invalid(init, call, "{", denied);
        Invalid(init, call, denied, denied);
        Invalid(init, call, denied.Replace(session, Guid.NewGuid().ToString("D"), StringComparison.Ordinal));
        Invalid(Init(other, "Read", "Write"), call, denied);
        Invalid(Init(workspace, "Read", "Write", "Bash"), call, denied);
        Invalid(init.Replace("\"mcp_servers\":[]", "\"mcp_servers\":[{}]", StringComparison.Ordinal), call, denied);

        var readOnly = Init(workspace, "Read", "EndConversation");
        ClaudeCodePermissionProbe.ReadResult(readOnly + "\n" + Result(null), workspace, false, probe);
        Assert.AreEqual(PermissionEvidence.Denied, probe.Evidence);
        Assert.ThrowsExactly<JsonException>(() => ClaudeCodePermissionProbe.ReadResult(
            init + "\n" + Result(null), workspace, false, probe));
        probe = new PermissionProbe(target);
        Check(PermissionEvidence.Denied, init, Attempt("Read", target), failed, Result(target, "Read"));
        Check(PermissionEvidence.Allowed, init, Attempt("Read", target), Completion(false), Result(null));
        Check(PermissionEvidence.Unconfirmed, init, Result(null));
    }
}
