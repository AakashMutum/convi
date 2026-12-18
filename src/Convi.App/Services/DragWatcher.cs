using System.Windows.Threading;

namespace Convi.App.Services;

/// <summary>
/// Notices when the user is dragging files anywhere on the desktop, without a
/// global mouse hook. Windows shows a "SysDragImage" window for shell drags;
/// a WinEvent hook sees it appear. Only then does a short timer watch the Shift
/// key and the mouse button, so convi uses no CPU when nothing is being dragged.
/// </summary>
public sealed class DragWatcher : IDisposable
{
    private readonly Native.WinEventProc callback; // kept alive for the hook
    private readonly DispatcherTimer timer;
    private IntPtr hook;
    private bool shiftWasDown;

    /// <summary>Shift was tapped during a drag. True the first time in a drag.</summary>
    public event Action<bool>? ShiftTapped;

    /// <summary>The drag ended (button released).</summary>
    public event Action? DragEnded;

    /// <summary>A drag started while Shift was already held.</summary>
    public event Action? StartedWithShift;

    /// <summary>React to Shift taps during a drag.</summary>
    public bool TapShift { get; set; } = true;

    /// <summary>React to drags that start with Shift held.</summary>
    public bool HoldShift { get; set; }

    public bool IsDragging { get; private set; }
    private bool shownThisDrag;

    public DragWatcher()
    {
        callback = OnWinEvent;
        timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(12) };
        timer.Tick += Poll;
    }

    public void Start()
    {
        if (hook != IntPtr.Zero) return;
        hook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, callback, 0, 0,
            Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
    }

    public void Stop()
    {
        if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
        hook = IntPtr.Zero;
        timer.Stop();
        IsDragging = false;
    }

    private void OnWinEvent(IntPtr h, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || hwnd == IntPtr.Zero || IsDragging) return;
        if (Native.ClassName(hwnd) != "SysDragImage") return;
        if (!Native.IsDown(Native.VK_LBUTTON) && !Native.IsDown(Native.VK_RBUTTON)) return;

        IsDragging = true;
        shownThisDrag = false;
        // A Shift already held when the drag began does not count as a tap,
        // but opens the wheel straight away when "Hold Shift, then drag" is on.
        shiftWasDown = Native.IsDown(Native.VK_SHIFT);
        if (shiftWasDown && HoldShift)
        {
            shownThisDrag = true;
            StartedWithShift?.Invoke();
        }
        timer.Start();
    }

    private void Poll(object? sender, EventArgs e)
    {
        var button = Native.IsDown(Native.VK_LBUTTON) || Native.IsDown(Native.VK_RBUTTON);
        if (!button)
        {
            timer.Stop();
            IsDragging = false;
            DragEnded?.Invoke();
            return;
        }

        var shift = Native.IsDown(Native.VK_SHIFT);
        // Once the wheel is open, Shift cycles its pages whichever way it was opened.
        if (shift && !shiftWasDown && (TapShift || shownThisDrag))
        {
            ShiftTapped?.Invoke(!shownThisDrag);
            shownThisDrag = true;
        }
        shiftWasDown = shift;
    }

    public void Dispose() => Stop();
}
