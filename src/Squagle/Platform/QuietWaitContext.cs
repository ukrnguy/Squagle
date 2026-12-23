using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace Squagle.Platform;

/// <summary>
/// The UI thread's synchronization context, with waits that don't run window messages. By default, when the UI thread
/// waits for a lock (say, the notebook writer holds the database for a few milliseconds), .NET lets Windows deliver
/// messages meanwhile. If one reaches XAML in the middle of its own work, XAML ends the app (0xc000027b, "reentrancy"):
/// the crash some starts had since v0.14. Here such a wait simply waits, as WPF does while it lays out.
/// </summary>
public sealed class QuietWaitContext : SynchronizationContext
{
    private readonly DispatcherQueueSynchronizationContext _inner;
    private readonly DispatcherQueue _queue;

    public QuietWaitContext(DispatcherQueue queue)
    {
        _queue = queue;
        _inner = new DispatcherQueueSynchronizationContext(queue);
        SetWaitNotificationRequired(); // makes .NET call Wait below
    }

    public override void Post(SendOrPostCallback d, object? state) => _inner.Post(d, state);
    public override void Send(SendOrPostCallback d, object? state) => _inner.Send(d, state);
    public override SynchronizationContext CreateCopy() => new QuietWaitContext(_queue);

    public override int Wait(IntPtr[] waitHandles, bool waitAll, int millisecondsTimeout) =>
        (int)WaitForMultipleObjectsEx((uint)waitHandles.Length, waitHandles, waitAll, unchecked((uint)millisecondsTimeout), false);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForMultipleObjectsEx(uint count, IntPtr[] handles, bool waitAll, uint milliseconds, bool alertable);
}
