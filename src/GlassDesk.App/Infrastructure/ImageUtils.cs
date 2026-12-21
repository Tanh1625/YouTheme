using System.IO;
using System.Windows.Media.Imaging;

namespace GlassDesk.App.Infrastructure;

/// <summary>
/// Decodes raw thumbnail bytes into frozen, memory-bounded BitmapImage instances.
/// </summary>
public static class ImageUtils
{
    public static BitmapImage? DecodeThumbnail(byte[]? bytes, int decodePixelWidth = 128)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = decodePixelWidth;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
