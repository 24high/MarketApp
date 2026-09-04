namespace Marketwatch.App.ViewModels;

/// <summary>A page in the main navigation.</summary>
public interface IPageViewModel
{
    /// <summary>Stable key used to restore the last open page.</summary>
    string PageKey { get; }

    string Title { get; }

    Task RefreshAsync(CancellationToken cancellationToken);
}
