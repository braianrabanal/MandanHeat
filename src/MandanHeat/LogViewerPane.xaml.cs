using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MandanHeat.Services;
using MandanHeat.ViewModels;

namespace MandanHeat;

/// <summary>Visor de registros grabados, dentro de la ventana principal.</summary>
public partial class LogViewerPane : UserControl
{
    public LogViewerPane()
    {
        InitializeComponent();
        Chart.ViewRequested += (from, to) => Vm?.SetView(from, to);
        Chart.ResetRequested += () => Vm?.ResetZoomCommand.Execute(null);
    }

    private LogViewerViewModel? Vm => DataContext as LogViewerViewModel;

    private void OnOpenFile(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV|*.csv" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) Vm?.OpenExternal(dialog.FileName);
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = Menu(sender);
        foreach (var group in vm.Available())
        {
            var parent = Item(group.Key);
            foreach (var column in group)
            {
                var item = Item(column.Unit.Length > 0 ? $"{column.Name} [{column.Unit}]" : column.Name);
                item.Click += (_, _) => vm.Add(column);
                parent.Items.Add(item);
            }
            menu.Items.Add(parent);
        }
        menu.IsOpen = true;
    }

    private void OnCompareClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = Menu(sender);
        foreach (var session in vm.Sessions.Where(s => s != vm.Selected))
        {
            var item = Item(session.FullTitle);
            item.Click += (_, _) => vm.CompareWith(session);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.T("No hay más sesiones"), IsEnabled = false });
        menu.IsOpen = true;
    }

    private static ContextMenu Menu(object button) => new() { PlacementTarget = (Button)button, Placement = PlacementMode.Bottom };
    // TextBlock: un «_» en el nombre no debe convertirse en tecla de acceso.
    private static MenuItem Item(string text) => new() { Header = new TextBlock { Text = text } };
}
