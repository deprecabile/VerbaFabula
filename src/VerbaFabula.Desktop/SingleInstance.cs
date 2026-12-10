using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Threading;

namespace VerbaFabula.Desktop;

internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle activation;
    private readonly MemoryMappedFile processId;
    private readonly RegisteredWaitHandle? listener;

    private SingleInstance(Action activate)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var key = $"VerbaFabula-{identity.User!.Value}";
        // Establish the event before electing the owner so simultaneous starts cannot lose a signal.
        // Campaigns are shared across sessions, foreground activation is specific to this desktop.
        activation = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Global\{key}-Activate");
        processId = MemoryMappedFile.CreateOrOpen($@"Local\{key}-Pid", sizeof(int));
        using var view = processId.CreateViewAccessor();
        mutex = new Mutex(false, $@"Global\{key}");
        bool primary;
        try { primary = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { primary = true; }
        if (!primary)
        {
            int pid = view.ReadInt32(0);
            if (pid > 0) AllowSetForegroundWindow(pid);
            activation.Set();
            return;
        }

        view.Write(0, Environment.ProcessId);
        var dispatcher = Dispatcher.CurrentDispatcher;
        listener = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) =>
        {
            if (!dispatcher.HasShutdownStarted) dispatcher.BeginInvoke(activate);
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public static bool TryStart(Action activate, out SingleInstance? instance)
    {
        instance = new SingleInstance(activate);
        if (instance.listener != null) return true;
        instance.Dispose();
        instance = null;
        return false;
    }

    public void Dispose()
    {
        listener?.Unregister(null);
        processId.Dispose();
        activation.Dispose();
        if (listener != null) mutex.ReleaseMutex();
        mutex.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
