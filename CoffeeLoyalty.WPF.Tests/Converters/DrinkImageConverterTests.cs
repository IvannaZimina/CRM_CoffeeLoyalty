using System;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoffeeLoyalty.WPF.Converters;
using Xunit;

namespace CoffeeLoyalty.WPF.Tests.Converters;

public sealed class DrinkImageConverterTests
{
    private const string DefaultImagePath =
        "assets/images/drinks/default_drink.png";

    private const string LogoImagePath =
        "assets/images/branding/logo_coffee_cup.png";

    // ==========================================
    // DEFAULT IMAGE FALLBACK
    // ==========================================

    [Fact]
    public void Convert_NullValue_ReturnsDefaultImage()
    {
        RunInSta(() =>
        {
            var converter = new DrinkImageConverter();

            var result = ConvertImage(converter, null);

            var expected = LoadResource(DefaultImagePath);

            AssertImagesEqual(expected, result);
            Assert.True(result.IsFrozen);
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    public void Convert_EmptyOrWhitespace_ReturnsDefaultImage(
        string input)
    {
        RunInSta(() =>
        {
            AssertDefaultImage(input);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(123)]
    [InlineData(true)]
    public void Convert_UnsupportedValueType_ReturnsDefaultImage(
        object input)
    {
        RunInSta(() =>
        {
            AssertDefaultImage(input);
        });
    }

    [Theory]
    [InlineData("non_existing_drink_test.png")]
    [InlineData("assets/images/drinks/non_existing_test.png")]
    [InlineData("invalid<>image.png")]
    [InlineData("Z:/non-existing-folder-test/drink.png")]
    public void Convert_MissingOrInvalidPath_ReturnsDefaultImage(
        string path)
    {
        RunInSta(() =>
        {
            AssertDefaultImage(path);
        });
    }

    // ==========================================
    // WPF RESOURCE LOADING
    // ==========================================

    [Fact]
    public void Convert_ExistingDefaultResource_ReturnsImage()
    {
        RunInSta(() =>
        {
            var converter = new DrinkImageConverter();

            var result = ConvertImage(
                converter,
                DefaultImagePath);

            var expected = LoadResource(DefaultImagePath);

            AssertImagesEqual(expected, result);
        });
    }

    [Theory]
    [InlineData("assets/images/branding/logo_coffee_cup.png")]
    [InlineData("assets\\images\\branding\\logo_coffee_cup.png")]
    [InlineData("/CoffeeLoyalty.WPF;component/assets/images/branding/logo_coffee_cup.png")]
    [InlineData("pack://application:,,,/CoffeeLoyalty.WPF;component/assets/images/branding/logo_coffee_cup.png")]
    public void Convert_ValidResourcePath_LoadsRequestedImage(
        string path)
    {
        RunInSta(() =>
        {
            var converter = new DrinkImageConverter();

            var fallback = ConvertImage(converter, null);

            var result = ConvertImage(converter, path);

            var expected = LoadResource(LogoImagePath);

            AssertImagesEqual(expected, result);

            Assert.NotSame(fallback, result);

            Assert.True(result.IsFrozen);
        });
    }

    [Fact]
    public void Convert_DefaultImageFilename_LoadsResource()
    {
        RunInSta(() =>
        {
            var converter = new DrinkImageConverter();

            var result = ConvertImage(
                converter,
                "default_drink.png");

            var expected = LoadResource(DefaultImagePath);

            AssertImagesEqual(expected, result);
        });
    }

    [Fact]
    public void Convert_MissingPackResource_ReturnsDefaultImage()
    {
        RunInSta(() =>
        {
            AssertDefaultImage(
                "pack://application:,,,/CoffeeLoyalty.WPF;" +
                "component/assets/images/drinks/missing_test.png");
        });
    }

    // ==========================================
    // LOCAL FILE LOADING
    // ==========================================

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Convert_ValidLocalFile_LoadsRequestedImage(
        bool useFileUri)
    {
        RunInSta(() =>
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                $"coffee-loyalty-{Guid.NewGuid():N}.png");

            try
            {
                CreateTestImage(path);

                var converter = new DrinkImageConverter();

                var input = useFileUri
                    ? new Uri(path).AbsoluteUri
                    : path;

                var result = ConvertImage(
                    converter,
                    input);

                Assert.Equal(2, result.PixelWidth);
                Assert.Equal(1, result.PixelHeight);
                Assert.True(result.IsFrozen);

                var fallback = ConvertImage(converter, null);

                Assert.NotSame(fallback, result);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        });
    }

    [Fact]
    public void Convert_RelativeLocalPath_LoadsImage()
    {
        RunInSta(() =>
        {
            var filename =
                $"test-drink-{Guid.NewGuid():N}.png";

            var fullPath = Path.Combine(
                AppContext.BaseDirectory,
                filename);

            try
            {
                CreateTestImage(fullPath);

                var converter = new DrinkImageConverter();

                var result = ConvertImage(
                    converter,
                    filename);

                Assert.Equal(2, result.PixelWidth);
                Assert.Equal(1, result.PixelHeight);
            }
            finally
            {
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
            }
        });
    }

    [Fact]
    public void Convert_CorruptedImage_ReturnsDefaultImage()
    {
        RunInSta(() =>
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                $"corrupted-drink-{Guid.NewGuid():N}.png");

            try
            {
                File.WriteAllText(
                    path,
                    "This file is not a valid PNG image.");

                AssertDefaultImage(path);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        });
    }

    // ==========================================
    // UNSUPPORTED URIS
    // ==========================================

    [Theory]
    [InlineData("https://example.com/drink.png")]
    [InlineData("http://example.com/drink.png")]
    [InlineData("ftp://example.com/drink.png")]
    [InlineData("file://remote-server/images/drink.png")]
    [InlineData("\\\\remote-server\\images\\drink.png")]
    public void Convert_RemoteImagePath_ReturnsDefaultImage(
        string path)
    {
        RunInSta(() =>
        {
            AssertDefaultImage(path);
        });
    }

    // ==========================================
    // RESOURCE MANAGEMENT
    // ==========================================

    [Fact]
    public void Convert_RepeatedFallback_ReusesDefaultImage()
    {
        RunInSta(() =>
        {
            var firstConverter = new DrinkImageConverter();

            var secondConverter = new DrinkImageConverter();

            var first = ConvertImage(
                firstConverter,
                null);

            var second = ConvertImage(
                firstConverter,
                string.Empty);

            var third = ConvertImage(
                secondConverter,
                "missing-drink.png");

            Assert.Same(first, second);
            Assert.Same(first, third);
            Assert.True(first.IsFrozen);
        });
    }

    [Fact]
    public void Convert_LocalImage_DoesNotLeaveFileLocked()
    {
        RunInSta(() =>
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                $"drink-lock-test-{Guid.NewGuid():N}.png");

            try
            {
                CreateTestImage(path);

                var converter = new DrinkImageConverter();

                var image = ConvertImage(converter, path);

                Assert.Equal(2, image.PixelWidth);

                // Opening the same file with exclusive access
                // verifies that the converter released its stream.
                using (var stream = File.Open(
                    path,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None))
                {
                    Assert.True(stream.CanWrite);
                }

                File.Delete(path);

                Assert.False(File.Exists(path));

                // The image must remain usable after
                // its source file has been deleted.
                Assert.Equal(2, image.PixelWidth);
                Assert.Equal(1, image.PixelHeight);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        });
    }

    // ==========================================
    // CONVERT BACK
    // ==========================================

    [Fact]
    public void ConvertBack_ReturnsBindingDoNothing()
    {
        RunInSta(() =>
        {
            var converter = new DrinkImageConverter();

            var result = converter.ConvertBack(
                null,
                typeof(string),
                null,
                CultureInfo.InvariantCulture);

            Assert.Same(Binding.DoNothing, result);
        });
    }

    // ==========================================
    // HELPER METHODS
    // ==========================================

    private static BitmapImage ConvertImage(
        DrinkImageConverter converter,
        object? value)
    {
        var result = converter.Convert(
            value,
            typeof(ImageSource),
            null,
            CultureInfo.InvariantCulture);

        return Assert.IsType<BitmapImage>(result);
    }

    private static void AssertDefaultImage(object? input)
    {
        var converter = new DrinkImageConverter();

        var expected = ConvertImage(converter, null);

        var result = ConvertImage(converter, input);

        Assert.Same(expected, result);
        Assert.True(result.IsFrozen);
    }

    private static BitmapSource LoadResource(string path)
    {
        var uri = new Uri(
            $"/CoffeeLoyalty.WPF;component/{path}",
            UriKind.Relative);

        var resource = Application.GetResourceStream(uri);

        Assert.NotNull(resource);

        using var stream = resource!.Stream;

        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        Assert.NotEmpty(decoder.Frames);

        return decoder.Frames[0];
    }

    private static void AssertImagesEqual(
        BitmapSource expected,
        BitmapSource actual)
    {
        Assert.Equal(expected.PixelWidth, actual.PixelWidth);
        Assert.Equal(expected.PixelHeight, actual.PixelHeight);

        var expectedPixels = GetPixels(expected);
        var actualPixels = GetPixels(actual);

        Assert.Equal(expectedPixels, actualPixels);
    }

    private static byte[] GetPixels(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(
            image,
            PixelFormats.Bgra32,
            null,
            0);

        var stride = converted.PixelWidth * 4;

        var pixels = new byte[
            stride * converted.PixelHeight];

        converted.CopyPixels(pixels, stride, 0);

        return pixels;
    }

    private static void CreateTestImage(string path)
    {
        // Create a small 2x1 PNG image containing
        // two different opaque pixels.
        byte[] pixels =
        {
            0, 0, 255, 255,
            0, 255, 0, 255
        };

        var bitmap = BitmapSource.Create(
            2,
            1,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            8);

        var encoder = new PngBitmapEncoder();

        encoder.Frames.Add(
            BitmapFrame.Create(bitmap));

        using var stream = File.Create(path);

        encoder.Save(stream);
    }

    // ==========================================
    // WPF STA TEST EXECUTION
    // ==========================================

    private static void RunInSta(Action test)
    {
        ExceptionDispatchInfo? capturedException = null;

        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                capturedException =
                    ExceptionDispatchInfo.Capture(exception);
            }
        });

        thread.SetApartmentState(ApartmentState.STA);

        thread.Start();
        thread.Join();

        capturedException?.Throw();
    }
}