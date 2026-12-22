using SkiaSharp;

namespace NordicAirPlayer.Services;

public static class AppIconGenerator
{
    public static void GenerateIconFiles(string pngPath, string icoPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(icoPath)!);

        File.WriteAllBytes(pngPath, RenderPngBytes(512));

        int[] icoSizes = [16, 32, 48, 64, 128, 256];
        var pngPayloads = icoSizes.Select(RenderPngBytes).ToList();

        using var fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header (6 bytes)
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)1); // Type 1 = ICO
        bw.Write((ushort)icoSizes.Length);

        int offset = 6 + 16 * icoSizes.Length;
        for (int i = 0; i < icoSizes.Length; i++)
        {
            int s = icoSizes[i];
            byte dim = s >= 256 ? (byte)0 : (byte)s;
            int len = pngPayloads[i].Length;

            bw.Write(dim);         // Width
            bw.Write(dim);         // Height
            bw.Write((byte)0);     // ColorCount
            bw.Write((byte)0);     // Reserved
            bw.Write((ushort)1);   // Planes
            bw.Write((ushort)32);  // BitCount
            bw.Write((uint)len);   // BytesInRes
            bw.Write((uint)offset);// ImageOffset

            offset += len;
        }

        foreach (var payload in pngPayloads)
            bw.Write(payload);
    }

    private static byte[] RenderPngBytes(int size)
    {
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        float inset = size * 0.055f;
        float rectSize = size - inset * 2f;
        float radius = rectSize * 0.235f;
        var cardRect = new SKRect(inset, inset, inset + rectSize, inset + rectSize);
        var cardRRect = new SKRoundRect(cardRect, radius, radius);

        // Subtle drop shadow
        using (var shadowPaint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColor.Parse("#440B2147"),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(1.2f, size * 0.028f))
        })
        {
            var shadowRect = new SKRoundRect(new SKRect(inset, inset + size * 0.018f, inset + rectSize, inset + rectSize + size * 0.018f), radius, radius);
            canvas.DrawRoundRect(shadowRect, shadowPaint);
        }

        canvas.Save();
        canvas.ClipRoundRect(cardRRect, SKClipOperation.Intersect, true);

        // Nordic fjord-to-arctic sky linear gradient
        using (var bgPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(inset, inset),
                new SKPoint(inset + rectSize, inset + rectSize),
                [SKColor.Parse("#6BC5FF"), SKColor.Parse("#1A78F2"), SKColor.Parse("#0B43A2")],
                [0f, 0.52f, 1f],
                SKShaderTileMode.Clamp)
        })
        {
            canvas.DrawRect(cardRect, bgPaint);
        }

        // Soft coral-aurora glow near top-right
        using (var auroraPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(
                new SKPoint(size * 0.78f, size * 0.24f),
                size * 0.42f,
                [SKColor.Parse("#66FF5E88"), SKColor.Parse("#00FF5E88")],
                SKShaderTileMode.Clamp)
        })
        {
            canvas.DrawRect(cardRect, auroraPaint);
        }

        // Diagonal top-left specular glass sheen
        using (var sheenPaint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(inset, inset),
                new SKPoint(size * 0.68f, size * 0.65f),
                [SKColor.Parse("#54FFFFFF"), SKColor.Parse("#00FFFFFF")],
                SKShaderTileMode.Clamp)
        })
        {
            canvas.DrawRect(cardRect, sheenPaint);
        }

        // Outer glass rim inside squircle
        using (var outerRim = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1f, size * 0.014f),
            Color = SKColor.Parse("#70FFFFFF")
        })
        {
            canvas.DrawRoundRect(cardRRect, outerRim);
        }

        float cx = size * 0.5f;
        float cy = size * 0.5f;
        float lensRadius = rectSize * 0.34f;

        // Center Liquid Glass Lens
        using (var lensFill = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(cx, cy - lensRadius),
                new SKPoint(cx, cy + lensRadius),
                [SKColor.Parse("#44FFFFFF"), SKColor.Parse("#1CFFFFFF")],
                SKShaderTileMode.Clamp)
        })
        {
            canvas.DrawCircle(cx, cy, lensRadius, lensFill);
        }

        using (var lensRim = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(1f, size * 0.014f),
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(cx - lensRadius, cy - lensRadius),
                new SKPoint(cx + lensRadius, cy + lensRadius),
                [SKColor.Parse("#DDFFFFFF"), SKColor.Parse("#33FFFFFF")],
                SKShaderTileMode.Clamp)
        })
        {
            canvas.DrawCircle(cx, cy, lensRadius, lensRim);
        }

        // 5 symmetric Nordic soundwave bars inside the lens (matching LUFS / waveform motif)
        float[] heightFactors = [0.34f, 0.66f, 0.94f, 0.74f, 0.40f];
        float barWidth = Math.Max(1.6f, size * 0.056f);
        float gap = size * 0.038f;
        float totalSpan = heightFactors.Length * barWidth + (heightFactors.Length - 1) * gap;
        float startX = cx - totalSpan * 0.5f;
        float maxBarH = lensRadius * 1.18f;

        for (int i = 0; i < heightFactors.Length; i++)
        {
            float bh = Math.Max(barWidth, maxBarH * heightFactors[i]);
            float bx = startX + i * (barWidth + gap);
            float by = cy - bh * 0.5f;
            var barRect = new SKRoundRect(new SKRect(bx, by, bx + barWidth, by + bh), barWidth * 0.5f);

            using var barPaint = new SKPaint { IsAntialias = true };
            if (i == 3)
            {
                // Peak coral-pink bar matching Playlist Loudness LUFS accent
                barPaint.Shader = SKShader.CreateLinearGradient(
                    new SKPoint(bx, by),
                    new SKPoint(bx, by + bh),
                    [SKColor.Parse("#FF8FAB"), SKColor.Parse("#FF4D79")],
                    SKShaderTileMode.Clamp);
            }
            else
            {
                barPaint.Color = i == 2 ? SKColors.White : SKColor.Parse("#EBF5FF");
            }

            canvas.DrawRoundRect(barRect, barPaint);
        }

        canvas.Restore();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
