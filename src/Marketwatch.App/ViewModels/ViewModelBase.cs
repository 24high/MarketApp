using CommunityToolkit.Mvvm.ComponentModel;

namespace Marketwatch.App.ViewModels;

/// <summary>
/// Base class for all view models. View models must never reference Avalonia types so they stay
/// testable without a UI thread.
/// </summary>
public abstract class ViewModelBase : ObservableObject;
