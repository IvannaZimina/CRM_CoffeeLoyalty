using System.Windows;
using System.Windows.Controls;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.ViewModels;
using Microsoft.Win32;

namespace CoffeeLoyalty.WPF.Views;

public partial class ImportExportView : UserControl
{
    public ImportExportView()
    {
        InitializeComponent();
    }

    private void BrowseExport_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportExportViewModel viewModel || !viewModel.CanSelectFiles)
            return;

        var dialog = new SaveFileDialog
        {
            Title = CoreResources.TitleJsonExportDialog,
            Filter = CoreResources.FilterJsonFiles,
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            CheckPathExists = true,
            FileName = "CoffeeLoyalty.json"
        };

        // Choose the path only. Export starts through the ViewModel command.
        if (ShowFileDialog(dialog) && ReferenceEquals(DataContext, viewModel))
            viewModel.ExportFilePath = dialog.FileName;
    }

    private void BrowseImport_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportExportViewModel viewModel || !viewModel.CanSelectFiles)
            return;

        var dialog = new OpenFileDialog
        {
            Title = CoreResources.TitleJsonImportDialog,
            Filter = CoreResources.FilterJsonFiles,
            DefaultExt = ".json",
            AddExtension = true,
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false
        };

        // Cancellation leaves the previous selection and operation state unchanged.
        if (ShowFileDialog(dialog) && ReferenceEquals(DataContext, viewModel))
            viewModel.ImportFilePath = dialog.FileName;
    }

    private bool ShowFileDialog(FileDialog dialog)
    {
        Window? owner = Window.GetWindow(this);
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true;
    }
}
