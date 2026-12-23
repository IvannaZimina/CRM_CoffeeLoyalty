using System.Windows.Controls;

namespace CoffeeLoyalty.WPF.Views;

// Presentation-only view.
// DataContext is supplied by the existing MainWindow
// navigation and DataTemplate infrastructure.

public partial class DrinksView : UserControl
{
    public DrinksView()
    {
        InitializeComponent();
    }
}