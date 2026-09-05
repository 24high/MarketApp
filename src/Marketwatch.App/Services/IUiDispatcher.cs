using Avalonia.Threading;

namespace Marketwatch.App.Services;

/// <summary>
/// Runs work on the UI thread. An abstraction rather than a direct call to Avalonia's dispatcher, so the
/// view models stay free of UI types and can be exercised in tests without a running UI thread.
/// </summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Dispatcher.UIThread.Post(action);
    }
}
