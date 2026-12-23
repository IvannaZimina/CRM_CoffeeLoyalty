using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace CoffeeLoyalty.WPF.Helpers;

// Manages user-selected local drink images.
// Packaged application image resources remain unchanged.

public static class DrinkImageStorage
{
    // ==========================================
    // STORAGE DIRECTORY
    // ==========================================

    public static string StorageDirectory =>
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "CoffeeLoyalty",
            "images",
            "drinks");

    // ==========================================
    // IMAGE VALIDATION
    // ==========================================

    public static void ValidateImage(string sourcePath)
    {
        using var stream =
            OpenValidatedImage(sourcePath);
    }

    // ==========================================
    // STORE SELECTED IMAGE
    // ==========================================

    public static string StoreImage(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(
            sourcePath);

        string fullSourcePath =
            Path.GetFullPath(sourcePath);

        string extension = Path
            .GetExtension(fullSourcePath)
            .ToLowerInvariant();

        // Validate the selected image before
        // creating any permanent file.

        using var sourceStream =
            OpenValidatedImage(fullSourcePath);

        Directory.CreateDirectory(
            StorageDirectory);

        // A unique filename prevents overwriting
        // images referenced by other drinks.

        string fileName =
            $"{Guid.NewGuid():N}{extension}";

        string destinationPath =
            Path.Combine(
                StorageDirectory,
                fileName);

        bool destinationCreated = false;

        try
        {
            using (
                var destinationStream = new FileStream(
                    destinationPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None))
            {
                destinationCreated = true;

                sourceStream.Position = 0;

                sourceStream.CopyTo(destinationStream);
            }

            return destinationPath;
        }
        catch
        {
            // Remove an incomplete file if copying fails.

            if (destinationCreated)
            {
                TryDeleteIncompleteFile(destinationPath);
            }

            throw;
        }
    }

    // ==========================================
    // OPEN AND VALIDATE LOCAL IMAGE
    // ==========================================

    private static FileStream OpenValidatedImage(
        string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(
            sourcePath);

        string fullPath = Path.GetFullPath(sourcePath);

        var fileUri = new Uri(
            fullPath,
            UriKind.Absolute);

        // Selected drink images must be local files.
        // Network paths and remote downloads are not supported.

        if (!fileUri.IsFile ||
            fileUri.IsUnc)
        {
            throw new InvalidDataException();
        }

        string extension = Path
            .GetExtension(fullPath)
            .ToLowerInvariant();

        if (extension is not ".png" and
            not ".jpg" and
            not ".jpeg")
        {
            throw new InvalidDataException();
        }

        var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        try
        {
            // Decode image data rather than trusting
            // the file extension alone.

            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);

            if (decoder is not PngBitmapDecoder &&
                decoder is not JpegBitmapDecoder)
            {
                throw new InvalidDataException();
            }

            if (decoder.Frames.Count == 0)
            {
                throw new InvalidDataException();
            }

            var frame = decoder.Frames[0];

            if (frame.PixelWidth <= 0 ||
                frame.PixelHeight <= 0)
            {
                throw new InvalidDataException();
            }

            stream.Position = 0;

            return stream;
        }
        catch
        {
            stream.Dispose();

            throw;
        }
    }

    // ==========================================
    // FILE CLEANUP
    // ==========================================

    private static void TryDeleteIncompleteFile(
        string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (IOException)
        {
            // Preserve the original storage exception.
        }
        catch (UnauthorizedAccessException)
        {
            // Preserve the original storage exception.
        }
    }
}