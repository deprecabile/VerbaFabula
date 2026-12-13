using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace VerbaFabula.Agents;

internal sealed record CliOutput(int ExitCode, string Output, string Error)
{
    internal static JsonDocument ParseJson(string json)
    {
        try { return JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false }); }
        // Duplicate detection decodes property names and can encounter an invalid UTF-16 escape.
        catch (InvalidOperationException e) { throw new JsonException(null, e); }
    }

    // An invalid UTF-16 escape in a value may surface only when the field is read.
    internal static string ReadString(JsonElement field)
    {
        try { return field.GetString() ?? throw new JsonException(); }
        catch (InvalidOperationException e) { throw new JsonException(null, e); }
    }
}

internal static class CliProcess
{
    private static readonly UTF8Encoding Utf8 = new(false);

    internal static ProcessStartInfo StartInfo(string executable, string work)
    {
        return new ProcessStartInfo(executable)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };
    }

    internal static async Task<CliOutput> RunAsync(ProcessStartInfo start, string context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException($"Impossibile avviare {Path.GetFileName(start.FileName)}. Verifica l’installazione della CLI e il percorso dell’eseguibile.", error);
        }
        void Stop()
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
        }
        using var cancellation = ct.Register(Stop);
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            try
            {
                await process.StandardInput.WriteAsync(context.AsMemory(), ct).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (IOException) { /* An early CLI exit is diagnosed below using its exit code. */ }
            finally
            {
                try { process.StandardInput.Close(); } catch (IOException) { }
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            // A descendant may still hold the pipes after the CLI parent has exited.
            try { await Task.WhenAll(stdout, stderr).WaitAsync(ct).ConfigureAwait(false); }
            finally
            {
                if (ct.IsCancellationRequested)
                {
                    // The pipe or WaitForExit callback can resume this method before
                    // Stop runs. Disposing the registration alone would skip the kill.
                    await cancellation.DisposeAsync().ConfigureAwait(false);
                    if (!process.HasExited)
                    {
                        Stop();
                        using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        try { await process.WaitForExitAsync(grace.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (grace.IsCancellationRequested) { }
                    }
                    ct.ThrowIfCancellationRequested();
                }
            }
        }
        ct.ThrowIfCancellationRequested();
        return new(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}
