using NetVips;
using VImage = NetVips.Image;

namespace Convi.Engines;

/// <summary>Small writers for formats libvips does not save: BMP and ICO.</summary>
public static class BitmapWriter
{
    private static readonly int[] IconSizes = [16, 24, 32, 48, 64, 128, 256];

    /// <summary>Converts any image to 8-bit sRGB with an alpha channel.</summary>
    public static VImage ToRgba(VImage image)
    {
        var img = image.Interpretation is Enums.Interpretation.Srgb or Enums.Interpretation.Rgb or Enums.Interpretation.Bw
            ? image
            : image.Colourspace(Enums.Interpretation.Srgb);
        if (img.Bands < 3) img = img.Colourspace(Enums.Interpretation.Srgb);
        if (img.Format != Enums.BandFormat.Uchar) img = img.Cast(Enums.BandFormat.Uchar);
        if (!img.HasAlpha()) img = img.Bandjoin(255);
        if (img.Bands > 4) img = img.ExtractBand(0, 4);
        // Always hand back a new reference so callers can dispose it safely.
        return ReferenceEquals(img, image) ? image.Copy() : img;
    }

    /// <summary>32-bit BMP (BGRA, bottom-up), readable by every Windows app.</summary>
    public static void WriteBmp(VImage image, string path)
    {
        using var rgba = ToRgba(image);
        int w = rgba.Width, h = rgba.Height;
        var pixels = rgba.WriteToMemory<byte>();
        var rowBytes = w * 4;
        var dataSize = rowBytes * h;

        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        // BITMAPFILEHEADER
        bw.Write((byte)'B'); bw.Write((byte)'M');
        bw.Write(14 + 40 + dataSize);
        bw.Write(0);
        bw.Write(14 + 40);
        // BITMAPINFOHEADER
        bw.Write(40); bw.Write(w); bw.Write(h);
        bw.Write((short)1); bw.Write((short)32);
        bw.Write(0); bw.Write(dataSize);
        bw.Write(2835); bw.Write(2835); // 72 dpi
        bw.Write(0); bw.Write(0);

        var row = new byte[rowBytes];
        for (var y = h - 1; y >= 0; y--)
        {
            Buffer.BlockCopy(pixels, y * rowBytes, row, 0, rowBytes);
            for (var i = 0; i < rowBytes; i += 4) (row[i], row[i + 2]) = (row[i + 2], row[i]);
            bw.Write(row);
        }
    }

    /// <summary>
    /// Multi-size ICO with PNG-compressed entries (supported since Windows Vista).
    /// The image is centred on a square canvas so it is not stretched.
    /// </summary>
    public static void WriteIco(VImage image, string path)
    {
        using var rgba = ToRgba(image);
        var side = Math.Max(rgba.Width, rgba.Height);
        using var square = rgba.Gravity(Enums.CompassDirection.Centre, side, side, extend: Enums.Extend.Background, background: [0.0, 0.0, 0.0, 0.0]);

        var sizes = IconSizes.Where(s => s <= Math.Max(side, 16)).ToList();
        var entries = sizes.Select(s =>
        {
            using var scaled = square.Resize((double)s / side, kernel: Enums.Kernel.Lanczos3);
            return (size: s, png: scaled.PngsaveBuffer(compression: 9));
        }).ToList();

        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write((short)0); bw.Write((short)1); bw.Write((short)entries.Count);
        var offset = 6 + 16 * entries.Count;
        foreach (var (size, png) in entries)
        {
            bw.Write((byte)(size >= 256 ? 0 : size));
            bw.Write((byte)(size >= 256 ? 0 : size));
            bw.Write((byte)0); bw.Write((byte)0);
            bw.Write((short)1); bw.Write((short)32);
            bw.Write(png.Length); bw.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in entries) bw.Write(png);
    }
}
