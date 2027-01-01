using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace MauveBar;

internal static class StartupPolicy
{
    internal const string Description = "MauveBar: optional delayed startup for the current Windows user.";
    internal const int DefaultDelay = 30;
    internal static readonly int[] Delays = { 0, 15, 30, 60, 120 };
    internal static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    internal static int NormalizeDelay(int seconds) => Array.IndexOf(Delays, seconds) >= 0 ? seconds : DefaultDelay;
    internal static string TaskName(string sid) => "MauveBar-" + sid;

    // COM interop maps HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND) to
    // FileNotFoundException on some runtimes, not always COMException.
    internal static bool IsMissingTask(Exception error)
    {
        if (error.HResult == unchecked((int)0x80070002)) return true;
        return error is System.Reflection.TargetInvocationException && error.InnerException != null
            && IsMissingTask(error.InnerException);
    }

    internal static string CreateXml(string sid, string exe, int seconds)
    {
        if (string.IsNullOrWhiteSpace(sid) || string.IsNullOrWhiteSpace(exe))
            throw new ArgumentException("Missing startup identity or executable.");
        XNamespace n = Ns;
        return new XElement(n + "Task", new XAttribute("version", "1.2"),
            new XElement(n + "RegistrationInfo", new XElement(n + "Description", Description)),
            new XElement(n + "Triggers", new XElement(n + "LogonTrigger",
                new XElement(n + "Enabled", true),
                new XElement(n + "UserId", sid),
                new XElement(n + "Delay", XmlConvert.ToString(TimeSpan.FromSeconds(NormalizeDelay(seconds)))))),
            new XElement(n + "Principals", new XElement(n + "Principal", new XAttribute("id", "Author"),
                new XElement(n + "UserId", sid),
                new XElement(n + "LogonType", "InteractiveToken"),
                new XElement(n + "RunLevel", "LeastPrivilege"))),
            new XElement(n + "Settings",
                new XElement(n + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(n + "DisallowStartIfOnBatteries", false),
                new XElement(n + "StopIfGoingOnBatteries", false),
                new XElement(n + "StartWhenAvailable", false),
                new XElement(n + "Enabled", true),
                new XElement(n + "Hidden", false),
                new XElement(n + "RunOnlyIfIdle", false),
                new XElement(n + "WakeToRun", false),
                new XElement(n + "ExecutionTimeLimit", "PT0S")),
            new XElement(n + "Actions", new XAttribute("Context", "Author"),
                new XElement(n + "Exec", new XElement(n + "Command", exe),
                    new XElement(n + "Arguments", "--startup"),
                    new XElement(n + "WorkingDirectory", Path.GetDirectoryName(exe) ?? "")))
            ).ToString(SaveOptions.DisableFormatting);
    }

    internal static (bool Owned, string Path, int Delay) ReadXml(string xml)
    {
        XNamespace n = Ns;
        var task = XElement.Parse(xml);
        var exec = task.Element(n + "Actions")?.Element(n + "Exec");
        var path = (string?)exec?.Element(n + "Command") ?? "";
        bool owned = (string?)task.Element(n + "RegistrationInfo")?.Element(n + "Description") == Description
            && (string?)exec?.Element(n + "Arguments") == "--startup" && path.Length != 0;
        var delay = (string?)task.Element(n + "Triggers")?.Element(n + "LogonTrigger")?.Element(n + "Delay");
        int seconds = 0;
        if (!string.IsNullOrEmpty(delay))
        {
            try { seconds = NormalizeDelay((int)XmlConvert.ToTimeSpan(delay).TotalSeconds); }
            catch { seconds = DefaultDelay; }
        }
        return (owned, path, seconds);
    }
}
