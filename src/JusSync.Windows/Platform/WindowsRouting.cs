using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using JusSync.Core;
using NAudio.CoreAudioApi;

namespace JusSync.Windows.Platform;

internal static class WindowsRouting
{
    private const string LockName = @"Local\JusSync.RouteLock";
    private const string PulseName = @"Local\JusSync.RoutePulse.";
    private static readonly object PulseLock = new();
    private static EventWaitHandle? currentPulse;

    public static void Beat()
    {
        lock (PulseLock) currentPulse?.Set();
    }

    private static void ReleasePulse()
    {
        lock (PulseLock)
        {
            currentPulse?.Dispose();
            currentPulse = null;
        }
    }
    private static readonly Role[] Roles = [Role.Console, Role.Multimedia, Role.Communications];

    private sealed record DefaultForRole(Role Role, string? Previous);
    private sealed record Lease(string VirtualId, DefaultForRole[] Roles, int Parent, long ParentStart, Guid Generation);

    public static void Acquire(string sourceId)
    {
        WithLock(() =>
        {
            using var enumerator = new MMDeviceEnumerator();
            var previous = Roles.Select(role => new DefaultForRole(role, Current(enumerator, role))).ToArray();
            if (previous.All(role => Same(role.Previous, sourceId))) return;
            if (File.Exists(AppFiles.RouteJournal))
                throw new InvalidOperationException("Restaure a rota anterior antes de iniciar novamente.");

            using Process parent = Process.GetCurrentProcess();
            var lease = new Lease(sourceId, previous, parent.Id, parent.StartTime.ToUniversalTime().Ticks, Guid.NewGuid());
            Directory.CreateDirectory(AppFiles.DirectoryPath);
            string temporary = AppFiles.RouteJournal + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(lease, Protocol.Json));
            File.Move(temporary, AppFiles.RouteJournal, true);

            try
            {
                var launch = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
                launch.ArgumentList.Add("--guard");
                launch.ArgumentList.Add(lease.Parent.ToString());
                launch.ArgumentList.Add(lease.ParentStart.ToString());
                launch.ArgumentList.Add(lease.Generation.ToString("N"));
                lock (PulseLock)
                {
                    currentPulse?.Dispose();
                    currentPulse = new EventWaitHandle(false, EventResetMode.AutoReset, PulseName + lease.Generation.ToString("N"));
                }
                using var watchdog = Process.Start(launch) ?? throw new IOException("O guardião de áudio não iniciou.");
                Beat();
                foreach (var role in previous.Where(role => !Same(role.Previous, sourceId))) Set(sourceId, role.Role);
                AppFiles.Log("Dispositivo virtual definido como padrão durante a sessão.");
            }
            catch (Exception ex)
            {
                AppFiles.Error("Aplicar rota automática", ex);
                try { RestoreCore(lease); }
                catch (Exception recoveryError) { AppFiles.Error("Desfazer troca parcial da rota", recoveryError); }
                throw;
            }
        });
    }

    public static bool HasLease => File.Exists(AppFiles.RouteJournal);

    public static bool Restore() => Restore(ownedOnly: false);

    public static bool RestoreOwned() => Restore(ownedOnly: true);

    private static bool Restore(bool ownedOnly)
    {
        if (!HasLease) return true;
        bool restored = false;
        WithLock(() =>
        {
            var lease = ReadLease();
            if (lease == null)
            {
                restored = !HasLease;
                if (restored) ReleasePulse();
                else AppFiles.Log("O registro de rota ainda existe, mas não pôde ser lido.");
                return;
            }
            if (ownedOnly && (lease.Parent != Environment.ProcessId ||
                !ProcessMatches(lease.Parent, lease.ParentStart))) return;

            restored = RestoreCore(lease);
        });
        return restored;
    }

    public static void Guard(int parent, long start, Guid generation)
    {
        bool Matches(Lease? lease) => lease is not null && lease.Parent == parent
            && lease.ParentStart == start && lease.Generation == generation;

        try
        {
            using var pulse = new EventWaitHandle(false, EventResetMode.AutoReset, PulseName + generation.ToString("N"));
            int missed = 0;
            while (Matches(ReadLease()))
            {
                missed = pulse.WaitOne(TimeSpan.FromSeconds(2)) ? 0 : missed + 1;
                bool ownerAlive = ProcessMatches(parent, start);
                if (ownerAlive && missed < 9) continue;

                AppFiles.Log(ownerAlive ? "Guardião acionado por falta de resposta." : "Guardião acionado após saída do processo.");
                for (int attempt = 1; attempt <= 6; attempt++)
                {
                    bool done = false;
                    try
                    {
                        WithLock(() =>
                        {
                            var current = ReadLease();
                            done = !Matches(current) || RestoreCore(current!);
                        });
                        if (done) return;
                    }
                    catch (Exception ex) { AppFiles.Error($"Guardião · tentativa {attempt}", ex); }

                    if (attempt < 6) Thread.Sleep(1500);
                }
                AppFiles.Log("A restauração segue pendente no registro de rota.");
                return;
            }
        }
        catch (Exception ex) { AppFiles.Error("Guardião de áudio", ex); }
    }

    public static void RecoverStale()
    {
        var lease = ReadLease();
        if (lease != null && !ProcessMatches(lease.Parent, lease.ParentStart)) Restore();
    }

    private static bool ProcessMatches(int pid, long start)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == start;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static Lease? ReadLease()
    {
        try { return JsonSerializer.Deserialize<Lease>(File.ReadAllText(AppFiles.RouteJournal), Protocol.Json); }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    private static bool RestoreCore(Lease lease)
    {
        using var enumerator = new MMDeviceEnumerator();
        var candidates = DeviceCatalog.Read(enumerator, DataFlow.Render, DeviceState.Active);
        bool complete = true;
        foreach (var role in lease.Roles)
        {
            try
            {
                string? current = Current(enumerator, role.Role);
                if (!RouteRestoration.ShouldRestore(lease.VirtualId, role.Previous, current)) continue;

                string? target = RouteRestoration.Target(lease.VirtualId, role.Previous, candidates);
                if (target == null)
                {
                    AppFiles.Log($"Restauração pendente para {role.Role} · nenhuma saída física ativa.");
                    complete = false;
                    continue;
                }

                Set(target, role.Role);
                bool released = !Same(Current(enumerator, role.Role), lease.VirtualId);
                complete &= released;
                var endpoint = candidates.FirstOrDefault(item => Same(item.Id, target));
                AppFiles.Log(released
                    ? $"Rota {role.Role} restaurada · {endpoint?.Name ?? "saída anterior"}."
                    : $"O Windows manteve a rota virtual para {role.Role}.");
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or InvalidCastException)
            {
                AppFiles.Error($"Restaurar rota {role.Role}", ex);
                complete = false;
            }
        }

        if (complete)
        {
            File.Delete(AppFiles.RouteJournal);
            ReleasePulse();
            AppFiles.Log("Rota do Windows liberada.");
        }

        return complete;
    }

    public static bool SetPhysicalIfUsing(string virtualId, string physicalId)
    {
        bool changed = false;
        WithLock(() =>
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (Role role in Roles)
            {
                if (!Same(Current(enumerator, role), virtualId)) continue;
                Set(physicalId, role);
                changed = true;
            }
        });
        return changed;
    }

    public static bool IsCurrent(string id)
    {
        using var enumerator = new MMDeviceEnumerator();
        return Same(id, Current(enumerator, Role.Multimedia)) || Same(id, Current(enumerator, Role.Console));
    }

    private static string? Current(MMDeviceEnumerator enumerator, Role role)
    {
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, role)) return null;
        using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role);
        return device.ID;
    }

    private static bool Same(string? a, string? b) => StringComparer.OrdinalIgnoreCase.Equals(a, b);

    private static void WithLock(Action action)
    {
        using var mutex = new Mutex(false, LockName);
        bool entered = false;
        try
        {
            try { entered = mutex.WaitOne(TimeSpan.FromSeconds(3)); }
            catch (AbandonedMutexException) { entered = true; }
            if (!entered) throw new IOException("A rota do Windows está ocupada.");
            action();
        }
        finally { if (entered) mutex.ReleaseMutex(); }
    }

    private static void Set(string id, Role role)
    {
        object policy = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"))!)!;
        try { Marshal.ThrowExceptionForHR(((IPolicyConfig)policy).SetDefaultEndpoint(id, role)); }
        finally { Marshal.ReleaseComObject(policy); }
    }

    // Audio Policy is private to Windows. The application also supports selecting a default manually.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int defaultFormat, out IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpoint, IntPtr mix);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, int defaultPeriod, out long period, out long minimum);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string id, ref long period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, out int mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string id, ref int mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int store, IntPtr key, IntPtr variant);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string id, int store, IntPtr key, IntPtr variant);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
    }
}
