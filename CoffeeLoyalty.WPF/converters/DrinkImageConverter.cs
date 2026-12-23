using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoffeeLoyalty.WPF.Converters;

// Resolves drink images and provides a default image
// when the requested image cannot be loaded.
public sealed class DrinkImageConverter : IValueConverter
{
    private const string AssemblyName = "CoffeeLoyalty.WPF";

    private const string ImagesFolder = "assets/images/";

    private const string DrinksFolder =
        ImagesFolder + "drinks/";

    private const string DefaultImagePath =
        DrinksFolder + "default_drink.png";

    private const string PackUriPrefix =
        "pack://application:,,,/";

    private const string ComponentPrefix =
        AssemblyName + ";component/";

    // Load the default image once and reuse it across views.
    private static readonly Lazy<ImageSource?> DefaultImage =
        new(() => TryLoadResource(DefaultImagePath));

    // ==========================================
    // VALUE CONVERSION
    // ==========================================

    public object Convert(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        if (value is string imagePath &&
            !string.IsNullOrWhiteSpace(imagePath))
        {
            var image = TryLoadImage(imagePath.Trim());

            if (image is not null)
                return image;
        }

        // If the default resource is unavailable,
        // leave image resolution to the WPF binding system.
        return (object?)DefaultImage.Value
            ?? DependencyProperty.UnsetValue;
    }

    public object ConvertBack(
        object? value,
        Type targetType,
        object? parameter,
        CultureInfo culture)
    {
        // Image conversion is display-only.
        return Binding.DoNothing;
    }

    // ==========================================
    // IMAGE PATH RESOLUTION
    // ==========================================

    private static ImageSource? TryLoadImage(string path)
    {
        try
        {
            var normalizedPath = path.Replace('\\', '/');

            // Resolve WPF pack URIs.
            if (normalizedPath.StartsWith(
                PackUriPrefix,
                StringComparison.OrdinalIgnoreCase))
            {
                var resourcePath =
                    normalizedPath[PackUriPrefix.Length..];

                return TryLoadResource(resourcePath);
            }

            // Resolve component resource paths.
            if (normalizedPath.TrimStart('/').StartsWith(
                ComponentPrefix,
                StringComparison.OrdinalIgnoreCase))
            {
                return TryLoadResource(normalizedPath);
            }

            // Resolve local file URIs.
            if (path.StartsWith(
                "file:",
                StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(
                        path,
                        UriKind.Absolute,
                        out var fileUri) &&
                    fileUri.IsFile &&
                    !fileUri.IsUnc)
                {
                    return TryLoadLocalFile(fileUri.LocalPath);
                }

                return null;
            }

            // Do not access remote or network locations.
            if (normalizedPath.StartsWith("//"))
                return null;

            // Resolve fully qualified local file paths.
            if (Path.IsPathFullyQualified(path))
                return TryLoadLocalFile(path);

            // Reject unsupported URI schemes and
            // ambiguous drive-relative paths.
            if (path.Contains(':'))
                return null;

            // Resolve packaged image resources.
            var resourceCandidate =
                normalizedPath.TrimStart('/');

            if (resourceCandidate.StartsWith(
                ImagesFolder,
                StringComparison.OrdinalIgnoreCase))
            {
                var resourceImage =
                    TryLoadResource(resourceCandidate);

                if (resourceImage is not null)
                    return resourceImage;
            }

            // A simple filename is resolved against
            // the existing drinks image directory.
            if (!resourceCandidate.Contains('/'))
            {
                var resourceImage = TryLoadResource(
                    DrinksFolder + resourceCandidate);

                if (resourceImage is not null)
                    return resourceImage;
            }

            // Resolve relative local paths against
            // the application directory, not the
            // current working directory.
            if (!Path.IsPathRooted(path))
            {
                var fullPath = Path.GetFullPath(
                    path,
                    AppContext.BaseDirectory);

                return TryLoadLocalFile(fullPath);
            }

            return null;
        }
        catch (Exception exception)
            when (IsImageLoadingException(exception))
        {
            return null;
        }
    }

    // ==========================================
    // WPF RESOURCE LOADING
    // ==========================================

    private static ImageSource? TryLoadResource(string path)
    {
        try
        {
            var resourcePath = path
                .Replace('\\', '/')
                .TrimStart('/');

            // Remove the assembly component prefix
            // when it is already present.
            if (resourcePath.StartsWith(
                ComponentPrefix,
                StringComparison.OrdinalIgnoreCase))
            {
                resourcePath =
                    resourcePath[ComponentPrefix.Length..];
            }

            // Only use the application's image resources.
            if (!resourcePath.StartsWith(
                ImagesFolder,
                StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (resourcePath.Contains("../") ||
                resourcePath.Contains(':'))
            {
                return null;
            }

            var resourceUri = new Uri(
                $"/{ComponentPrefix}{resourcePath}",
                UriKind.Relative);

            var resourceInfo =
                Application.GetResourceStream(resourceUri);

            if (resourceInfo is null)
                return null;

            using var stream = resourceInfo.Stream;

            return CreateBitmapImage(stream);
        }
        catch (Exception exception)
            when (IsImageLoadingException(exception))
        {
            return null;
        }
    }

    // ==========================================
    // LOCAL FILE LOADING
    // ==========================================

    private static ImageSource? TryLoadLocalFile(string path)
    {
        try
        {
            // Reject UNC and device paths.
            var normalizedPath = path.Replace('\\', '/');

            if (normalizedPath.StartsWith("//"))
                return null;

            if (!File.Exists(path))
                return null;

            using var stream = File.OpenRead(path);

            return CreateBitmapImage(stream);
        }
        catch (Exception exception)
            when (IsImageLoadingException(exception))
        {
            return null;
        }
    }

    // ==========================================
    // BITMAP CREATION
    // ==========================================

    private static BitmapImage CreateBitmapImage(Stream stream)
    {
        var bitmap = new BitmapImage();

        bitmap.BeginInit();

        // Load image data immediately so that the
        // source stream can be closed after loading.
        bitmap.CacheOption = BitmapCacheOption.OnLoad;

        bitmap.StreamSource = stream;

        bitmap.EndInit();

        // Allow reuse across WPF components and threads.
        bitmap.Freeze();

        return bitmap;
    }

    // ==========================================
    // ERROR HANDLING
    // ==========================================

    private static bool IsImageLoadingException(
        Exception exception)
    {
        return exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or FormatException
            or NotSupportedException
            or InvalidOperationException
            or SecurityException
            or COMException;
    }
}