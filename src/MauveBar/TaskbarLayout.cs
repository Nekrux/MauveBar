using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Automation;

namespace MauveBar;

// UI Automation calls are read-only and isolated from the UI thread.
// A stuck provider cannot create a queue of pending scans.
internal sealed class TaskbarLayout : IDisposable
{
    internal sealed record Snapshot(IntPtr Handle, TaskbarNative.Rect Bounds,
        GapLayout.Span[] Occupied, long Timestamp);
    private volatile Snapshot? _snapshot;
    private volatile bool _stopped;
    private long _requested;
    private long _completed;
    public bool Pending => Interlocked.Read(ref _requested) != Interlocked.Read(ref _completed);
    public string Status => Pending ? "Rilevamento in corso" : _snapshot == null ? "Rilevamento non disponibile" : "Rilevamento completato";
    private readonly AutoResetEvent _wake = new(false);
    public Snapshot? Latest => _snapshot;
    public void Request()
    {
        if (_stopped) return;
        Interlocked.Increment(ref _requested);
        _wake.Set();
    }

    public TaskbarLayout()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "MauveBar taskbar layout" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    private void Run()
    {
        try
        {
            while (!_stopped)
            {
                _wake.WaitOne();
                if (_stopped) break;
                long request = Interlocked.Read(ref _requested);
                if (request != Interlocked.Read(ref _completed))
                {
                    try
                    {
                        if (TaskbarNative.TryGetBar(out var handle, out var bar))
                        {
                            var occupied = new List<GapLayout.Span>();
                            var root = AutomationElement.FromHandle(handle);
                            var cache = new CacheRequest();
                            cache.Add(AutomationElement.BoundingRectangleProperty);
                            cache.Add(AutomationElement.IsOffscreenProperty);
                            cache.TreeScope = TreeScope.Element;
                            cache.AutomationElementMode = AutomationElementMode.None;
                            var controls = new OrCondition(
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.SplitButton),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.RadioButton),
                                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Image));
                            using (cache.Activate())
                            {
                                foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, controls))
                                {
                                    var r = element.Cached.BoundingRectangle;
                                    if (element.Cached.IsOffscreen || r.IsEmpty || r.Width <= 0 || r.Height <= 0
                                        || !double.IsFinite(r.Left) || !double.IsFinite(r.Right)
                                        || r.Bottom <= bar.Top || r.Top >= bar.Bottom
                                        || r.Width >= bar.Width * .95) continue;
                                    double left = Math.Max(bar.Left, r.Left), right = Math.Min(bar.Right, r.Right);
                                    if (right > left) occupied.Add(new((int)Math.Floor(left), (int)Math.Ceiling(right)));
                                }
                            }
                            if (!_stopped)
                                _snapshot = occupied.Count > 0 ? new(handle, bar, occupied.ToArray(), Environment.TickCount64) : null;
                        }
                        else _snapshot = null;
                    }
                    catch { _snapshot = null; }
                    finally { Interlocked.Exchange(ref _completed, request); }
                }
            }
        }
        finally { _wake.Dispose(); }
    }

    public void Dispose()
    {
        _stopped = true;
        try { _wake.Set(); } catch (ObjectDisposedException) { }
    }
}
