using Avalonia.Threading;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Pixeller.Helpers;

/// <summary>
/// Runs work with a delayed wait cursor. Callers must guarantee non-reentrancy per flag
/// and must not block the UI thread inside "work" before returning the Task.
/// </summary>
public static class WaitCursorHelper
{
    public static Task RunWithWaitCursorAsync(Func<Task> work, Action<bool> setWaitVisual, int msDelay = 300)
    {
        ArgumentNullException.ThrowIfNull(work);

        return RunWithWaitCursorAsync(async () =>
        {
            await work().ConfigureAwait(true);
            return true;
        }, setWaitVisual, msDelay);
    }

    public static Task<T> RunWithWaitCursorAsync<T>(Task<T> task, Action<bool> setWaitVisual, int msDelay = 300)
    {
        ArgumentNullException.ThrowIfNull(task);
        return RunWithWaitCursorAsync(() => task, setWaitVisual, msDelay);
    }

    public static async Task<T> RunWithWaitCursorAsync<T>(Func<Task<T>> work, Action<bool> setWaitVisual, int msDelay = 300)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(setWaitVisual);
        ArgumentOutOfRangeException.ThrowIfNegative(msDelay);
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("WaitCursorHelper must be called on the UI thread.");

        CancellationTokenSource cts = new();
        var delayTask = Task.Delay(msDelay, cts.Token);
        try
        {
            var workTask = work();
            var winner = await Task.WhenAny(workTask, delayTask).ConfigureAwait(true);
            if (ReferenceEquals(winner, delayTask) && !workTask.IsCompleted)
                setWaitVisual(true);

            return await workTask.ConfigureAwait(true);
        }
        finally
        {
            cts.Cancel();
            try { await delayTask.ConfigureAwait(true); }
            catch (OperationCanceledException) { }

            try { setWaitVisual(false); }
            finally { cts.Dispose(); }
        }
    }
}
