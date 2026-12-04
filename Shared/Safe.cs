using Microsoft.UI.Dispatching;
using System.Runtime.CompilerServices;

namespace PersonalApps;

/// <summary>
/// Keeps an error in one callback from ending the app. <c>Application.UnhandledException</c> hears the
/// errors in WinUI's own events (a click, text that changed, an element loaded), but an error in any of
/// these ends the app at once, with nothing in error.log (each tried by throwing in it, 1 Dec 2026):
/// code queued with TryEnqueue, a DispatcherQueueTimer's tick, what follows an await in an async void
/// method, an interaction tracker's owner, a window procedure, a hook, and a thread of the app's own.
/// So those go through here: the error is logged and the app goes on.
/// </summary>
public static class Safe
{
    /// <summary>
    /// Call once, first thing in the app's constructor: from then on an error after an await on the window's
    /// thread is logged, and an error that does end the app leaves a line in error.log.
    /// </summary>
    public static void TakeOver()
    {
        SynchronizationContext.SetSynchronizationContext(new Context(DispatcherQueue.GetForCurrentThread()));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ThisApp.Log($"ending: {e.ExceptionObject}");
    }

    /// <summary>How many errors the app has gone on after. What the failed code was changing may be half done: an app that can start again unseen does so when this isn't 0.</summary>
    public static int Errors => _errors;

    private static int _errors;

    public static void Report(Exception e, string where)
    {
        Interlocked.Increment(ref _errors);
        ThisApp.Log($"{where}: {e}");
    }

    public static void Run(Action run, [CallerMemberName] string where = "")
    {
        try
        {
            run();
        }
        catch (Exception e)
        {
            Report(e, where);
        }
    }

    /// <summary>TryEnqueue, for code whose error must not end the app. False when the thread's queue has ended, or is already gone with its window.</summary>
    public static bool Post(this DispatcherQueue? queue, Action run, [CallerMemberName] string where = "") =>
        queue?.TryEnqueue(() => Run(run, where)) ?? false;

    public static bool Post(this DispatcherQueue? queue, DispatcherQueuePriority priority, Action run, [CallerMemberName] string where = "") =>
        queue?.TryEnqueue(priority, () => Run(run, where)) ?? false;

    /// <summary>A timer's tick, for code whose error must not end the app. A timer that failed stops, rather than fail again and again.</summary>
    public static void OnTick(this DispatcherQueueTimer timer, Action<DispatcherQueueTimer> tick, [CallerMemberName] string where = "") =>
        timer.Tick += (t, _) =>
        {
            try
            {
                tick(t);
            }
            catch (Exception e)
            {
                t.Stop();
                Report(e, where);
            }
        };

    /// <summary>
    /// What follows an await runs on the window's thread through this, as through WinUI's own context,
    /// except that an error is logged. An async void method's error comes here too.
    /// </summary>
    private sealed class Context(DispatcherQueue queue) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback run, object? state) => queue.TryEnqueue(() =>
        {
            try
            {
                run(state);
            }
            catch (Exception e)
            {
                Report(e, "after an await");
            }
        });

        public override void Send(SendOrPostCallback run, object? state) => throw new NotSupportedException();

        public override SynchronizationContext CreateCopy() => new Context(queue);
    }
}
