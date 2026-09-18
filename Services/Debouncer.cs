namespace HusnaPOS.Services;

public class Debouncer : IDisposable
{
    private CancellationTokenSource? _cts;

    public async Task DebounceAsync(Func<Task> action, int delayMs = 300)
    {
        var prev = _cts;
        var cts = new CancellationTokenSource();
        _cts = cts;
        prev?.Cancel();
        prev?.Dispose();
        try
        {
            await Task.Delay(delayMs, cts.Token);
            await action();
        }
        catch (TaskCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
