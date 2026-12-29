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
public sealed record DeckCodeScanTexts(string Title, string Hint, string NoDeck, string Back)
{
    /// <summary>The camera looks for the code of a match someone nearby hosts, and not for a deck's.</summary>
    public bool ForMatch { get; init; }
    /// <summary>Whether a code's text is one of those the camera looks for.</summary>
    public static bool Accepts(string text, bool forMatch) => forMatch ? LanPlay.IsCode(text) : DeckCode.Parse(text) != null;
}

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

    /// <summary>The largest file that is opened. A photo of a phone's camera has some 5 to 15 MB.</summary>
    internal const int MaxFileBytes = 32 * 1024 * 1024;
    // Decoded whole, 24 million pixels take 96 MB for a moment. A camera's JPEG is made smaller while it is decoded, so it can have more.
    private const long MaxPixels = 24_000_000, MaxSampledPixels = 220_000_000;
    // A photo has far more pixels than a code needs.
    private const int Longest = 2400;

    /// <summary>
    /// The text of the QR code in a picture, or null when none can be read; a file that is no picture has no code. Runs off the UI thread. Throws
    /// <see cref="InvalidDataException"/> for a picture that is too large to open, before it is decoded.
    /// </summary>
    internal static Task<string?> ReadAsync(Stream picture) => Task.Run(() =>
    {
        using var bytes = Copy(picture);
        // An SVG is text, which Avalonia does not draw.
        if (bytes.Length < 2_000_000 && new StreamReader(bytes).ReadToEnd() is var text && text.Contains("<svg", StringComparison.OrdinalIgnoreCase)) return DeckCodeReader.ReadSvg(text);
        bytes.Position = 0;
        PictureHeader header;
        try { header = PictureHeader.Read(bytes); }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException) { return null; }
        if (header.PixelCount > (header.Sampled ? MaxSampledPixels : MaxPixels)) throw new InvalidDataException($"A picture of {header.Width} x {header.Height} is too large.");
        return ArtworkCache.ReadOnce(bytes, header, Longest, bitmap =>
        {
            var (gray, width, height) = Gray(bitmap);
            return DeckCodeReader.Read(gray, width, height).Text;
        });
    });

    /// <summary>The file in memory, read no further than the limit: a stream from another app may not know its length.</summary>
    private static MemoryStream Copy(Stream picture)
    {
        var bytes = new MemoryStream();
        var part = new byte[81920];
        for (int read; (read = picture.Read(part)) > 0;)
        {
            if (bytes.Length + read > MaxFileBytes) throw new InvalidDataException("The file is too large.");
            bytes.Write(part, 0, read);
        }
        bytes.Position = 0;
        return bytes;
    }

    /// <summary>A picture's brightness, one byte a pixel, on white where it is transparent.</summary>
    internal static (byte[] Gray, int Width, int Height) Gray(Bitmap bitmap)
    {
        int width = bitmap.PixelSize.Width, height = bitmap.PixelSize.Height;
        var pixels = new byte[width * height * 4];
        var pinned = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            // Gray and other formats too are turned into this one.
            using var target = new LockedFramebuffer(pinned.AddrOfPinnedObject(), bitmap.PixelSize, width * 4, new global::Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul, null);
            bitmap.CopyPixels(target);
        }
        finally { pinned.Free(); }
        var gray = new byte[width * height];
        for (int p = 0; p < gray.Length; p++)
        {
            int blue = pixels[p * 4], green = pixels[p * 4 + 1], red = pixels[p * 4 + 2], clear = 255 - pixels[p * 4 + 3];
            // The pixels are premultiplied, so what is clear is added as white.
            gray[p] = (byte)Math.Min(255, ((red * 77 + green * 150 + blue * 29) >> 8) + clear);
        }
        return (gray, width, height);
    }
}
