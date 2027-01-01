using System;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace MauveBar;

// Only called by an explicit startup setting or the installer. No polling, elevation,
// service installation, stored credentials or registry startup entries.
internal static class StartupTask
{
    internal sealed record Status(bool Exists, bool Enabled, bool CurrentCopy, int Delay, string? Error = null);
    private static string CurrentExe => Environment.ProcessPath ?? throw new InvalidOperationException("Eseguibile non disponibile.");
    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("Account Windows non disponibile.");
    }

    internal static Status Inspect()
    {
        try
        {
            return WithFolder((folder, sid) =>
            {
                object? task = Find(folder, StartupPolicy.TaskName(sid));
                if (task == null) return new Status(false, false, false, StartupPolicy.DefaultDelay);
                try
                {
                    dynamic t = task;
                    var info = StartupPolicy.ReadXml((string)t.Xml);
                    if (!info.Owned) return new Status(true, false, false, StartupPolicy.DefaultDelay, "Attività omonima non riconosciuta.");
                    return new Status(true, (bool)t.Enabled, SamePath(info.Path, CurrentExe), info.Delay);
                }
                finally { Release(task); }
            });
        }
        catch (Exception ex) { return new Status(false, false, false, StartupPolicy.DefaultDelay, ex.Message); }
    }

    internal static void Configure(bool enabled, int delay, bool onlyCurrentCopy = false)
    {
        WithFolder((folder, sid) =>
        {
            dynamic f = folder;
            string name = StartupPolicy.TaskName(sid);
            object? existing = Find(folder, name);
            try
            {
                if (existing != null)
                {
                    dynamic t = existing;
                    var info = StartupPolicy.ReadXml((string)t.Xml);
                    if (!info.Owned) throw new InvalidOperationException("Attività omonima non riconosciuta; non sarà modificata.");
                    if (!enabled && onlyCurrentCopy && !SamePath(info.Path, CurrentExe)) return false;
                }
                if (!enabled)
                {
                    if (existing != null)
                    {
                        try { f.DeleteTask(name, 0); }
                        catch (Exception ex) when (StartupPolicy.IsMissingTask(ex)) { }
                    }
                    return true;
                }
                // TASK_CREATE_OR_UPDATE (6), TASK_LOGON_INTERACTIVE_TOKEN (3).
                object registered = f.RegisterTask(name, StartupPolicy.CreateXml(sid, CurrentExe, delay), 6, sid, null, 3, null);
                Release(registered);
                return true;
            }
            finally { Release(existing); }
        });
    }

    internal static void EnableFromInstaller()
    {
        var current = Inspect();
        if (current.Error != null) throw new InvalidOperationException(current.Error);
        if (current.Exists && (!current.Enabled || current.CurrentCopy)) return;
        Configure(true, current.Enabled ? current.Delay : StartupPolicy.DefaultDelay);
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static object? Find(object folder, string name)
    {
        try { return ((dynamic)folder).GetTask(name); }
        catch (Exception ex) when (StartupPolicy.IsMissingTask(ex))
        { return null; }
    }

    private static T WithFolder<T>(Func<object, string, T> operation)
    {
        object? service = null, folder = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Utilità di pianificazione non disponibile.");
            service = Activator.CreateInstance(type) ?? throw new InvalidOperationException("Utilità di pianificazione non disponibile.");
            dynamic s = service;
            s.Connect(null, null, null, null);
            folder = s.GetFolder(@"\");
            return operation(folder, CurrentSid());
        }
        finally { Release(folder); Release(service); }
    }

    private static void Release(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
    }
}
