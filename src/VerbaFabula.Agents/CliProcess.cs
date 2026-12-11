using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace VerbaFabula.Agents;

internal sealed record CliOutput(int ExitCode, string Output, string Error);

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
            throw new InvalidOperationException($"Impossibile avviare {start.FileName}. Verifica l’installazione della CLI e il percorso dell’eseguibile.", error);
        }
        using var cancellation = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        });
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
            finally { ct.ThrowIfCancellationRequested(); }
        }
        ct.ThrowIfCancellationRequested();
        return new(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}
