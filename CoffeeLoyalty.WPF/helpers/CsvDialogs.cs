using CoffeeLoyalty.Core.Interfaces.Services;
using Microsoft.Win32;
using R = CoffeeLoyalty.Core.resources.CoreResources;

namespace CoffeeLoyalty.WPF.Helpers;

public interface ICsvDialogs
{
    string? Save(CsvCategory category);
    string? Open();
    bool Confirm(string summary);
}

public sealed class CsvDialogs : ICsvDialogs
{
    public string? Save(CsvCategory category)
    {
        var dialog = new SaveFileDialog
        {
            Title = R.CsvExport, DefaultExt = ".csv", Filter = R.CsvFilter,
            FileName = $"CoffeeLoyalty-{category}-{DateTime.Today:yyyy-MM-dd}.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            AddExtension = true, CheckPathExists = true, OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? Open()
    {
        var dialog = new OpenFileDialog
        {
            Title = R.CsvImport, DefaultExt = ".csv", Filter = R.CsvFilter,
            CheckFileExists = true, CheckPathExists = true, Multiselect = false
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public bool Confirm(string summary) =>
        DialogHelper.Confirm(summary + Environment.NewLine + R.CsvConfirm, R.CsvImport);
}
