using Avalonia.Threading;

namespace Watermark.MobileUI.Platform;

/// <summary>Runs an existing operation with one optional platform lease and an expiration token.</summary>
public sealed class MobileLongOperation(Func<string, Action, Action?> begin)
{
    public Task RunAsync(string name, Func<CancellationToken, Task> work, CancellationToken token)
        => Dispatcher.UIThread.InvokeAsync(async () =>
        {
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(token);
            Action? release = null;
            Task? expiration = null;
            var finished = false;

            void Release()
            {
                Dispatcher.UIThread.VerifyAccess();
                var end = release;
                release = null;
                end?.Invoke();
            }

            void Expire()
            {
                // UIKit invokes expiration synchronously on the main thread.
                Dispatcher.UIThread.VerifyAccess();
                if (finished || expiration is not null) return;
                expiration = operation.CancelAsync();
                Release();
            }

            try
            {
                operation.Token.ThrowIfCancellationRequested();
                release = begin(name, Expire);
                operation.Token.ThrowIfCancellationRequested();
                await work(operation.Token);
            }
            finally
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    finished = true;
                    Release();
                });
                if (expiration is not null)
                {
                    try { await expiration; }
                    catch (AggregateException ex) { Console.WriteLine("Litograph operation cancellation: " + ex.GetType().Name); }
                }
            }
        });
}

/// <summary>Applies the screen flag to the current foreground window while work is active.</summary>
public sealed class MobileForegroundScreen
{
    private Action<bool>? window;
    private int operations;

    public void SetWindow(Action<bool>? next)
    {
        if (window == next) return;
        window?.Invoke(false);
        window = next;
        window?.Invoke(operations > 0);
    }

    public void ClearWindow(Action<bool> current)
    {
        if (window == current) SetWindow(null);
    }

    public Action Begin()
    {
        if (operations == 0) window?.Invoke(true);
        operations++;
        var ended = false;
        return () =>
        {
            if (ended) return;
            ended = true;
            if (--operations == 0) window?.Invoke(false);
        };
    }
}
