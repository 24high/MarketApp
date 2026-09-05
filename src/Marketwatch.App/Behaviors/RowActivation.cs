using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Marketwatch.App.Behaviors;

/// <summary>
/// Runs a command when a row is activated — double click or Enter.
/// <para>
/// Implemented as an attached property rather than as code-behind per view: four tables need the same
/// behaviour, and repeating an event handler in four files is how they drift apart.
/// </para>
/// </summary>
public static class RowActivation
{
    /// <summary>Command executed with the selected row as its parameter.</summary>
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<DataGrid, ICommand?>("Command", typeof(RowActivation));

    static RowActivation() => CommandProperty.Changed.AddClassHandler<DataGrid>(OnCommandChanged);

    public static ICommand? GetCommand(DataGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        return grid.GetValue(CommandProperty);
    }

    public static void SetCommand(DataGrid grid, ICommand? value)
    {
        ArgumentNullException.ThrowIfNull(grid);

        grid.SetValue(CommandProperty, value);
    }

    private static void OnCommandChanged(DataGrid grid, AvaloniaPropertyChangedEventArgs args)
    {
        grid.RemoveHandler(InputElement.DoubleTappedEvent, OnDoubleTapped);
        grid.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);

        if (args.NewValue is not ICommand)
        {
            return;
        }

        // The DataGrid marks a double click on a cell as handled (that is how it starts editing), so a
        // plain "+= DoubleTapped" never fires. The handler is registered for handled events as well,
        // and on the tunnelling pass, to see the click before the grid consumes it.
        grid.AddHandler(
            InputElement.DoubleTappedEvent,
            OnDoubleTapped,
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            handledEventsToo: true);

        grid.AddHandler(
            InputElement.KeyDownEvent,
            OnKeyDown,
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    private static void OnDoubleTapped(object? sender, RoutedEventArgs args)
    {
        // The event passes this control twice, once tunnelling and once bubbling. Marking it handled on
        // the first pass keeps a single click from opening two browser tabs.
        if (args.Handled)
        {
            return;
        }

        args.Handled = Activate(sender);
    }

    private static void OnKeyDown(object? sender, RoutedEventArgs args)
    {
        if (args.Handled || args is not KeyEventArgs { Key: Key.Enter or Key.Return })
        {
            return;
        }

        args.Handled = Activate(sender);
    }

    /// <summary>Runs the command for the selected row; returns whether anything happened.</summary>
    private static bool Activate(object? sender)
    {
        if (sender is not DataGrid grid || grid.SelectedItem is not { } row)
        {
            return false;
        }

        ICommand? command = GetCommand(grid);

        if (command?.CanExecute(row) != true)
        {
            return false;
        }

        command.Execute(row);
        return true;
    }
}
