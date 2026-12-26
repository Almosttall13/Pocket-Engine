using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using PocketEngine.Client.DeckCodes;

namespace PocketEngine.Client.Avalonia;

/// <summary>What the camera gave: a deck's code, nothing when the player went back, or that the camera could not be used and why.</summary>
public sealed record DeckCodeScan(string? Text, DeckCodeScanFailure Failure = DeckCodeScanFailure.None);
public enum DeckCodeScanFailure { None, NotAllowed, NoCamera }

/// <summary>What the camera's screen says, in the player's language.</summary>
public sealed record DeckCodeScanTexts(string Title, string Hint, string NoDeck, string Back);

/// <summary>Where deck codes come from and go to: the host's camera, and picture files through the platform's own dialogs.</summary>
public static class DeckCodeHost
{
    /// <summary>Opens the camera until it reads a deck's code or the player goes back. Set by a host that has one (Android); without it only pictures can be opened.</summary>
    public static Func<DeckCodeScanTexts, Task<DeckCodeScan>>? Scan { get; set; }

    /// <summary>Asks for a picture and opens it; null when none was chosen. The checks put their own files here.</summary>
    internal static Func<TopLevel, string, Task<Stream?>> OpenPicture { get; set; } = async (window, title) =>
    {
        var pictures = new FilePickerFileType(title) { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp", "*.svg"], MimeTypes = ["image/*"], AppleUniformTypeIdentifiers = ["public.image"] };
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [pictures] });
        if (files.Count == 0) return null;
        using var file = files[0];
        return await file.OpenReadAsync();
    };

    /// <summary>Asks where to save a picture and opens that file; null when no place was chosen.</summary>
    internal static Func<TopLevel, string, string, Task<Stream?>> SavePicture { get; set; } = async (window, title, name) =>
    {
        using var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = name, DefaultExtension = "png", ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("PNG") { Patterns = ["*.png"], MimeTypes = ["image/png"] }],
        });
        return file == null ? null : await file.OpenWriteAsync();
    };

    /// <summary>The text of the QR code in a picture, or null when none can be read. Runs off the UI thread; a file that is no picture has no code.</summary>
    internal static Task<string?> ReadAsync(Stream picture) => Task.Run(() =>
    {
        using var bytes = new MemoryStream();
        picture.CopyTo(bytes);
        bytes.Position = 0;
        // An SVG is text, which Avalonia does not draw.
        if (bytes.Length < 2_000_000 && new StreamReader(bytes).ReadToEnd() is var text && text.Contains("<svg", StringComparison.OrdinalIgnoreCase)) return DeckCodeReader.ReadSvg(text);
        bytes.Position = 0;
        try
        {
            using var bitmap = new Bitmap(bytes);
            return Read(bitmap);
        }
        // Avalonia says only this much of a file it cannot decode.
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException or IOException) { return null; }
    });

    private const int Longest = 2400;

    private static string? Read(Bitmap bitmap)
    {
        // A photo has far more pixels than a code needs.
        double longest = Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        if (longest > Longest)
        {
            var size = new global::Avalonia.PixelSize(Math.Max(1, (int)(bitmap.PixelSize.Width * Longest / longest)), Math.Max(1, (int)(bitmap.PixelSize.Height * Longest / longest)));
            using var smaller = bitmap.CreateScaledBitmap(size, BitmapInterpolationMode.MediumQuality);
            return Read(smaller);
        }
        var (gray, width, height) = Gray(bitmap);
        return DeckCodeReader.Read(gray, width, height).Text;
    }

    /// <summary>A picture's brightness, one byte a pixel, on white where it is transparent.</summary>
    internal static (byte[] Gray, int Width, int Height) Gray(Bitmap bitmap)
    {
        int width = bitmap.PixelSize.Width, height = bitmap.PixelSize.Height;
        bool redFirst = bitmap.Format == PixelFormat.Rgba8888;
        if (!redFirst && bitmap.Format != PixelFormat.Bgra8888) throw new NotSupportedException("Unexpected pixel format " + bitmap.Format + ".");
        bool opaque = bitmap.AlphaFormat == AlphaFormat.Opaque;
        var pixels = new byte[width * height * 4];
        var pinned = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { bitmap.CopyPixels(new global::Avalonia.PixelRect(bitmap.PixelSize), pinned.AddrOfPinnedObject(), pixels.Length, width * 4); }
        finally { pinned.Free(); }
        var gray = new byte[width * height];
        for (int p = 0; p < gray.Length; p++)
        {
            int first = pixels[p * 4], green = pixels[p * 4 + 1], third = pixels[p * 4 + 2], clear = opaque ? 0 : 255 - pixels[p * 4 + 3];
            // Decoded pixels are premultiplied, so what is clear is added as white.
            gray[p] = (byte)Math.Min(255, (((redFirst ? first : third) * 77 + green * 150 + (redFirst ? third : first) * 29) >> 8) + clear);
        }
        return (gray, width, height);
    }

    /// <summary>The picture of a code, black on white with its quiet zone, a whole number of pixels to a module.</summary>
    internal static WriteableBitmap Draw(bool[,] modules, int scale)
    {
        int size = (modules.GetLength(0) + 2 * DeckCodeWriter.QuietZone) * scale;
        var picture = new WriteableBitmap(new global::Avalonia.PixelSize(size, size), new global::Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var target = picture.Lock();
        var row = new int[size];
        for (int y = 0; y < size; y++)
        {
            int j = y / scale - DeckCodeWriter.QuietZone;
            for (int x = 0; x < size; x++)
            {
                int i = x / scale - DeckCodeWriter.QuietZone;
                bool dark = j >= 0 && i >= 0 && j < modules.GetLength(0) && i < modules.GetLength(1) && modules[j, i];
                row[x] = unchecked((int)(dark ? 0xFF000000 : 0xFFFFFFFF));
            }
            System.Runtime.InteropServices.Marshal.Copy(row, 0, target.Address + y * target.RowBytes, size);
        }
        return picture;
    }
}
