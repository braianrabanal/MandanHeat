using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MandanHeat.ViewModels;

namespace MandanHeat;

/// <summary>Gráfica en directo dentro de la ventana principal, encima de las fichas.</summary>
public partial class ChartPane : UserControl
{
    public ChartPane() => InitializeComponent();

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ChartViewModel vm) return;
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom };
        foreach (var (hardware, sources) in vm.Sources())
        {
            var parent = new MenuItem { Header = new TextBlock { Text = hardware } };
            foreach (var s in sources.Where(s => vm.Series.All(x => x.Id != s.Id)))
            {
                var item = new MenuItem { Header = new TextBlock { Text = s.Name } };
                item.Click += (_, _) => vm.Add(s);
                parent.Items.Add(item);
            }
            if (parent.Items.Count > 0) menu.Items.Add(parent);
        }
        menu.IsOpen = true;
    }
}
