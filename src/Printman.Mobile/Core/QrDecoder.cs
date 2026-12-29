using ZXing;
using ZXing.Common;

namespace Printman.Mobile.Core;

/// <summary>Reads a QR code from a camera luminance plane (the Y plane of NV21 / YUV_420_888).</summary>
public static class QrDecoder
{
    private static readonly List<BarcodeFormat> QrOnly = new() { BarcodeFormat.QR_CODE };

    public static string? DecodeLuminance(byte[] luma, int width, int height)
    {
        if (luma == null || width <= 0 || height <= 0 || luma.Length < width * height) return null;
        var reader = new BarcodeReaderGeneric
        {
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = QrOnly,
            },
        };

        // Preview frames are landscape while the phone is held in portrait. QR detection does
        // not depend on rotation, so the same buffer works for both orientations.
        // The center square is decoded first (fast); the full frame is the fallback for small codes.
        var side = Math.Min(width, height);
        var cropX = (width - side) / 2;
        var cropY = (height - side) / 2;
        var center = new PlanarYUVLuminanceSource(luma, width, height, cropX, cropY, side, side, false);
        var result = reader.Decode(center);
        if (!string.IsNullOrEmpty(result?.Text)) return result!.Text;

        var full = new PlanarYUVLuminanceSource(luma, width, height, 0, 0, width, height, false);
        return reader.Decode(full)?.Text;
    }
}
