using SkiaSharp;
using System.Security.Cryptography;
using System.Text;

namespace NordicAirPlayer.Services;

public sealed class MetadataAndCoverService
{
    public static readonly string[] SupportedExtensions =
        [".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".wma", ".opus"];

    public static bool IsSupportedAudioFile(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public (string Title, string Artist, string Album, int TrackNumber, double DurationSeconds, string CoverPath) ReadMetadata(string filePath)
    {
        string fallbackTitle = Path.GetFileNameWithoutExtension(filePath);
        string title = fallbackTitle;
        string artist = "Unknown Artist";
        string album = "Single";
        int trackNumber = 0;
        double durationSeconds = 0;
        byte[]? embeddedArt = null;

        try
        {
            using var tagFile = TagLib.File.Create(filePath);
            if (!string.IsNullOrWhiteSpace(tagFile.Tag.Title))
                title = tagFile.Tag.Title.Trim();
            if (tagFile.Tag.Performers is { Length: > 0 } && !string.IsNullOrWhiteSpace(tagFile.Tag.Performers[0]))
                artist = string.Join(", ", tagFile.Tag.Performers.Where(p => !string.IsNullOrWhiteSpace(p)));
            else if (!string.IsNullOrWhiteSpace(tagFile.Tag.FirstAlbumArtist))
                artist = tagFile.Tag.FirstAlbumArtist.Trim();

            if (!string.IsNullOrWhiteSpace(tagFile.Tag.Album))
                album = tagFile.Tag.Album.Trim();
            else
                album = artist != "Unknown Artist" ? $"{artist} — Singles" : "Singles";

            trackNumber = (int)tagFile.Tag.Track;
            if (tagFile.Properties?.Duration.TotalSeconds > 0)
                durationSeconds = tagFile.Properties.Duration.TotalSeconds;

            if (tagFile.Tag.Pictures is { Length: > 0 } && tagFile.Tag.Pictures[0].Data?.Data is { Length: > 0 } picBytes)
                embeddedArt = picBytes;
        }
        catch
        {
            // Fall back to filename if tags are missing or malformed.
        }

        string coverPath = EnsureCoverImage(filePath, album, artist, embeddedArt);
        return (title, artist, album, trackNumber, durationSeconds, coverPath);
    }

    public static string EnsureCoverImage(string audioPath, string album, string artist, byte[]? embeddedArt)
    {
        AppPaths.EnsureCreated();
        string hash = ComputeShortHash($"{album}|{artist}");
        string cachedPath = Path.Combine(AppPaths.CoversDir, $"{hash}.png");

        if (embeddedArt is { Length: > 0 })
        {
            string embeddedPath = Path.Combine(AppPaths.CoversDir, $"{hash}_art.png");
            if (!File.Exists(embeddedPath))
            {
                try
                {
                    using var bmp = SKBitmap.Decode(embeddedArt);
                    if (bmp is not null)
                    {
                        using var surface = SKSurface.Create(new SKImageInfo(360, 360));
                        var canvas = surface.Canvas;
                        using var img = SKImage.FromBitmap(bmp);
                        using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
                        canvas.DrawImage(img, new SKRect(0, 0, 360, 360), paint);
                        using var snapshot = surface.Snapshot();
                        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 92);
                        using var fs = File.OpenWrite(embeddedPath);
                        data.SaveTo(fs);
                        return embeddedPath;
                    }
                }
                catch
                {
                    // Fall through to folder or procedural cover.
                }
            }
            else
            {
                return embeddedPath;
            }
        }

        // Check sidecar album artwork in audio folder
        string? dir = Path.GetDirectoryName(audioPath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            foreach (var name in new[] { "cover.jpg", "cover.png", "folder.jpg", "folder.png", "front.jpg", "front.png" })
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        if (!File.Exists(cachedPath))
            GenerateNordicCover(cachedPath, album, artist, Math.Abs(hash.GetHashCode()));

        return cachedPath;
    }

    public static string? ImportCustomCoverImage(string sourceImagePath)
    {
        if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
            return null;

        AppPaths.EnsureCreated();
        using var bmp = SKBitmap.Decode(sourceImagePath);
        if (bmp is null || bmp.Width <= 0 || bmp.Height <= 0)
            return null;

        int side = Math.Min(bmp.Width, bmp.Height);
        float srcX = (bmp.Width - side) * 0.5f;
        float srcY = (bmp.Height - side) * 0.5f;
        var srcRect = new SKRect(srcX, srcY, srcX + side, srcY + side);

        const int targetSize = 400;
        using var surface = SKSurface.Create(new SKImageInfo(targetSize, targetSize));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        using var img = SKImage.FromBitmap(bmp);
        using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
        canvas.DrawImage(img, srcRect, new SKRect(0, 0, targetSize, targetSize), paint);

        string outPath = Path.Combine(AppPaths.CoversDir, $"custom_{Guid.NewGuid():N}.png");
        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 92);
        using var fs = File.OpenWrite(outPath);
        encoded.SaveTo(fs);
        return outPath;
    }

    public static void GenerateNordicCover(string outputPath, string album, string artist, int styleSeed)
    {
        const int size = 360;
        using var surface = SKSurface.Create(new SKImageInfo(size, size));
        var canvas = surface.Canvas;
        int variant = Math.Abs(styleSeed) % 8;

        switch (variant)
        {
            case 0: // Misty Fjord Mountains (inspired by "Fjord Light")
                DrawGradientBg(canvas, size, SKColor.Parse("#D9E6F2"), SKColor.Parse("#8AA9C6"), SKColor.Parse("#4C6B8A"));
                DrawSoftMountain(canvas, size, 0.50f, 0.25f, SKColor.Parse("#718FA8"), SKColor.Parse("#59758E"));
                DrawSoftMountain(canvas, size, 0.56f, 0.72f, SKColor.Parse("#58738E"), SKColor.Parse("#3D556E"));
                DrawWaterReflection(canvas, size, 0.64f, SKColor.Parse("#B5CCE0"), SKColor.Parse("#48647F"));
                break;

            case 1: // Pine & Fog (minimalist nordic mist)
                DrawGradientBg(canvas, size, SKColor.Parse("#E3ECEB"), SKColor.Parse("#B7C9C7"), SKColor.Parse("#7A9391"));
                DrawMistBand(canvas, size, 0.45f, SKColor.Parse("#99FFFFFF"));
                DrawPineSilhouettes(canvas, size, SKColor.Parse("#4A6360"), SKColor.Parse("#65807C"));
                break;

            case 2: // Glass Etudes (liquid glass geometric shapes)
                DrawGradientBg(canvas, size, SKColor.Parse("#EFF3F8"), SKColor.Parse("#DCE5F2"), SKColor.Parse("#C9D6E8"));
                using (var p1 = new SKPaint { Color = SKColor.Parse("#759BB2C9"), IsAntialias = true })
                    canvas.DrawCircle(size * 0.42f, size * 0.44f, size * 0.22f, p1);
                using (var p2 = new SKPaint { Color = SKColor.Parse("#88FFFFFF"), IsAntialias = true })
                    canvas.DrawRoundRect(new SKRoundRect(new SKRect(size * 0.34f, size * 0.26f, size * 0.76f, size * 0.68f), 18), p2);
                using (var p3 = new SKPaint { Color = SKColor.Parse("#558FA8C4"), IsAntialias = true })
                    canvas.DrawRect(size * 0.22f, size * 0.52f, size * 0.30f, size * 0.28f, p3);
                break;

            case 3: // Boreal Drift (aurora night sky over dark water)
                DrawGradientBg(canvas, size, SKColor.Parse("#0B1626"), SKColor.Parse("#13283F"), SKColor.Parse("#09111E"));
                using (var aurora = new SKPaint
                {
                    IsAntialias = true,
                    MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 28),
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(40, 220),
                        new SKPoint(310, 40),
                        [SKColor.Parse("#CC2BD9A8"), SKColor.Parse("#BB2589F5"), SKColor.Parse("#AA7F4FFF")],
                        SKShaderTileMode.Clamp)
                })
                {
                    var path = new SKPath();
                    path.MoveTo(40, 210);
                    path.CubicTo(120, 110, 210, 170, 310, 55);
                    path.LineTo(335, 115);
                    path.CubicTo(230, 225, 130, 165, 65, 250);
                    path.Close();
                    canvas.DrawPath(path, aurora);
                }
                DrawWaterReflection(canvas, size, 0.74f, SKColor.Parse("#223D5A"), SKColor.Parse("#08101C"));
                break;

            case 4: // Winter Mono (minimalist warm cream & two-tone vinyl rings)
                DrawGradientBg(canvas, size, SKColor.Parse("#F5EFE6"), SKColor.Parse("#EFE6DA"), SKColor.Parse("#E7DDD0"));
                using (var leftDisc = new SKPaint { Color = SKColor.Parse("#D5C4B0"), IsAntialias = true })
                    canvas.DrawArc(new SKRect(size * 0.16f, size * 0.16f, size * 0.84f, size * 0.84f), 90, 180, true, leftDisc);
                using (var rightDisc = new SKPaint { Color = SKColor.Parse("#6F6258"), IsAntialias = true })
                    canvas.DrawArc(new SKRect(size * 0.16f, size * 0.16f, size * 0.84f, size * 0.84f), -90, 180, true, rightDisc);
                using (var innerDisc = new SKPaint { Color = SKColor.Parse("#BFA995"), IsAntialias = true })
                    canvas.DrawCircle(size * 0.5f, size * 0.5f, size * 0.12f, innerDisc);
                using (var spindle = new SKPaint { Color = SKColor.Parse("#F5EFE6"), IsAntialias = true })
                    canvas.DrawCircle(size * 0.5f, size * 0.5f, size * 0.045f, spindle);
                break;

            case 5: // Birch & Air (pale silver winter forest trunks)
                DrawGradientBg(canvas, size, SKColor.Parse("#ECEFF2"), SKColor.Parse("#DFE5EB"), SKColor.Parse("#CFD7DF"));
                DrawBirchForest(canvas, size);
                break;

            case 6: // Solstice IV (bold cobalt, coral & ice geometric circles)
                DrawGradientBg(canvas, size, SKColor.Parse("#F0F4FA"), SKColor.Parse("#E4ECF7"), SKColor.Parse("#DAE4F2"));
                using (var cobalt = new SKPaint { Color = SKColor.Parse("#2255CC"), IsAntialias = true })
                    canvas.DrawArc(new SKRect(-size * 0.15f, size * 0.10f, size * 0.72f, size * 0.97f), -90, 180, true, cobalt);
                using (var ice = new SKPaint { Color = SKColor.Parse("#92BAE8"), IsAntialias = true })
                    canvas.DrawCircle(size * 0.74f, size * 0.72f, size * 0.28f, ice);
                using (var coral = new SKPaint { Color = SKColor.Parse("#EF5A52"), IsAntialias = true })
                    canvas.DrawCircle(size * 0.66f, size * 0.34f, size * 0.14f, coral);
                using (var navyArc = new SKPaint { Color = SKColor.Parse("#193D99"), IsAntialias = true })
                    canvas.DrawArc(new SKRect(size * 0.25f, size * 0.58f, size * 0.75f, size * 1.08f), 180, 180, true, navyArc);
                break;

            default: // Harbor Dawn (soft peach sky over calm slate sea)
                DrawGradientBg(canvas, size, SKColor.Parse("#F7D9D2"), SKColor.Parse("#EADCE3"), SKColor.Parse("#BBD1E3"));
                DrawWaterReflection(canvas, size, 0.54f, SKColor.Parse("#92B2CC"), SKColor.Parse("#6F90AC"));
                using (var horizonGlow = new SKPaint { Color = SKColor.Parse("#88FCE6DF"), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14) })
                    canvas.DrawRect(0, size * 0.48f, size, size * 0.09f, horizonGlow);
                break;
        }

        // Subtle glass sheen across top-left corner
        using var sheen = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(size * 0.8f, size * 0.8f),
                [SKColor.Parse("#36FFFFFF"), SKColor.Parse("#00FFFFFF")],
                SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(0, 0, size, size, sheen);

        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 94);
        using var fs = File.OpenWrite(outputPath);
        encoded.SaveTo(fs);
    }

    private static void DrawGradientBg(SKCanvas canvas, int size, SKColor c1, SKColor c2, SKColor c3)
    {
        using var paint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(0, size),
                [c1, c2, c3],
                [0f, 0.55f, 1f],
                SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(0, 0, size, size, paint);
    }

    private static void DrawSoftMountain(SKCanvas canvas, int size, float peakY, float peakX, SKColor top, SKColor bottom)
    {
        var path = new SKPath();
        path.MoveTo(0, size * 0.66f);
        path.LineTo(size * peakX, size * peakY);
        path.LineTo(size, size * 0.66f);
        path.Close();
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, size * peakY), new SKPoint(0, size * 0.66f), [top, bottom], SKShaderTileMode.Clamp)
        };
        canvas.DrawPath(path, paint);
    }

    private static void DrawWaterReflection(SKCanvas canvas, int size, float startY, SKColor top, SKColor bottom)
    {
        using var paint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, size * startY), new SKPoint(0, size), [top, bottom], SKShaderTileMode.Clamp)
        };
        canvas.DrawRect(0, size * startY, size, size * (1 - startY), paint);
    }

    private static void DrawMistBand(SKCanvas canvas, int size, float y, SKColor color)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = color,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 22)
        };
        canvas.DrawRect(0, size * y, size, size * 0.18f, paint);
    }

    private static void DrawPineSilhouettes(SKCanvas canvas, int size, SKColor dark, SKColor light)
    {
        float[] xs = [0.10f, 0.22f, 0.36f, 0.52f, 0.68f, 0.82f, 0.92f];
        float[] hs = [0.32f, 0.42f, 0.28f, 0.46f, 0.35f, 0.40f, 0.30f];
        for (int i = 0; i < xs.Length; i++)
        {
            var p = new SKPath();
            float cx = size * xs[i];
            float topY = size * (0.95f - hs[i]);
            p.MoveTo(cx, topY);
            p.LineTo(cx - 28, size);
            p.LineTo(cx + 28, size);
            p.Close();
            using var paint = new SKPaint { IsAntialias = true, Color = i % 2 == 0 ? dark : light };
            canvas.DrawPath(p, paint);
        }
    }

    private static void DrawBirchForest(SKCanvas canvas, int size)
    {
        float[] xs = [0.08f, 0.20f, 0.31f, 0.44f, 0.57f, 0.69f, 0.81f, 0.92f];
        float[] widths = [14f, 20f, 11f, 22f, 15f, 18f, 12f, 19f];
        using var barkPaint = new SKPaint { Color = SKColor.Parse("#F8FAFC"), IsAntialias = true };
        using var shadowPaint = new SKPaint { Color = SKColor.Parse("#B5C0CC"), IsAntialias = true };
        using var markPaint = new SKPaint { Color = SKColor.Parse("#566270"), IsAntialias = true };

        for (int i = 0; i < xs.Length; i++)
        {
            float x = size * xs[i];
            float w = widths[i];
            canvas.DrawRect(x, 0, w, size, i % 2 == 0 ? barkPaint : shadowPaint);
            for (int m = 1; m <= 6; m++)
                canvas.DrawRect(x + (m % 2 == 0 ? 2 : w * 0.45f), m * 52 + (i * 11 % 23), w * 0.42f, 3.2f, markPaint);
        }
    }

    private static string ComputeShortHash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input.ToLowerInvariant()));
        return Convert.ToHexString(bytes[..8]);
    }
}
