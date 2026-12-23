using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Helpers;
using CoffeeLoyalty.WPF.ViewModels;
using Microsoft.Win32;

namespace CoffeeLoyalty.WPF.Views;

// Presentation-only dialog for creating or editing a drink.
// Validation is delegated to DrinkDialogViewModel.
// Image file management is delegated to DrinkImageStorage.

public partial class DrinkDialogWindow : Window
{
    private readonly DrinkDialogViewModel _viewModel;

    // A selected image is not copied into permanent
    // storage until the user accepts valid form data.

    private string? _pendingImagePath;

    // ==========================================
    // CONSTRUCTOR
    // ==========================================

    public DrinkDialogWindow(
        DrinkDialogViewModel viewModel)
    {
        _viewModel = viewModel
            ?? throw new ArgumentNullException(
                nameof(viewModel));

        InitializeComponent();

        DataContext = _viewModel;

        UpdateImageName();
    }

    // ==========================================
    // IMAGE SELECTION
    // ==========================================

    private void BrowseImage_Click(
        object sender,
        RoutedEventArgs e)
    {
        var fileDialog = new OpenFileDialog
        {
            Title =
                CoreResources.TitleSelectDrinkImage,

            Filter =
                CoreResources.FilterDrinkImageFiles,

            CheckFileExists = true,

            CheckPathExists = true,

            ValidateNames = true,

            Multiselect = false,

            InitialDirectory =
                ResolveImageDirectory()
        };

        // Cancelling the file picker leaves
        // the existing image unchanged.

        if (fileDialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            string selectedPath =
                fileDialog.FileName;

            // Reject invalid or unreadable files
            // before updating the preview.

            DrinkImageStorage.ValidateImage(
                selectedPath);

            _pendingImagePath = selectedPath;

            _viewModel.DrinkImageLink =
                selectedPath;

            UpdateImageName();
        }
        catch (Exception exception)
        {
            Trace.TraceWarning(
                "Drink image selection failed: {0}",
                exception.GetType().Name);

            DialogHelper.ShowError(
                CoreResources.ErrorDrinkImageInvalid,
                CoreResources.TitleError);
        }
    }

    // ==========================================
    // REMOVE IMAGE
    // ==========================================

    private void RemoveImage_Click(
        object sender,
        RoutedEventArgs e)
    {
        _pendingImagePath = null;

        _viewModel.RemoveImage();

        UpdateImageName();
    }

    // ==========================================
    // SAVE
    // ==========================================

    private void Save_Click(
        object sender,
        RoutedEventArgs e)
    {
        // Keep the dialog open when form
        // validation fails.

        if (!_viewModel.TryAccept())
        {
            return;
        }

        // Copy a newly selected image into
        // permanent application image storage.

        if (_pendingImagePath is not null)
        {
            try
            {
                string storedPath =
                    DrinkImageStorage.StoreImage(
                        _pendingImagePath);

                _viewModel.DrinkImageLink =
                    storedPath;

                _pendingImagePath = null;

                UpdateImageName();

                // Recreate the accepted detached
                // model with the permanent image path.

                if (!_viewModel.TryAccept())
                {
                    return;
                }
            }
            catch (Exception exception)
            {
                Trace.TraceWarning(
                    "Drink image storage failed: {0}",
                    exception.GetType().Name);

                DialogHelper.ShowError(
                    CoreResources.ErrorDrinkImageSaveFailed,
                    CoreResources.TitleError);

                return;
            }
        }

        DialogResult = true;
    }

    // ==========================================
    // IMAGE FILENAME PRESENTATION
    // ==========================================

    private void UpdateImageName()
    {
        string? imagePath =
            _viewModel.DrinkImageLink;

        if (string.IsNullOrWhiteSpace(imagePath))
        {
            ImageNameText.Text =
                CoreResources.MsgNoDrinkImageSelected;

            ImageNameText.ToolTip = null;

            return;
        }

        ImageNameText.Text =
            Path.GetFileName(imagePath);

        ImageNameText.ToolTip =
            imagePath;
    }

    // ==========================================
    // IMAGE PICKER DIRECTORY
    // ==========================================

    private static string ResolveImageDirectory()
    {
        // Prefer existing application-managed images.

        if (Directory.Exists(
                DrinkImageStorage.StorageDirectory))
        {
            return DrinkImageStorage.StorageDirectory;
        }

        // Use the application's asset directory
        // when it exists as a physical directory.

        string assetsDirectory = Path.Combine(
            AppContext.BaseDirectory,
            "assets",
            "images",
            "drinks");

        if (Directory.Exists(assetsDirectory))
        {
            return assetsDirectory;
        }

        // Packaged WPF resources do not require
        // a physical assets directory.

        return Environment.GetFolderPath(
            Environment.SpecialFolder.MyPictures);
    }
}