using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.BatchMockups.Common;
using Microsoft.Extensions.Caching.Memory;
using SixLabors.ImageSharp.Processing;

namespace APCS.Infrastructure.Services;

/// <summary>
/// Prepares mock-up base photos with <see cref="IMockupMapGenerator"/> and stores the derived
/// helper images next to the photo.
/// </summary>
public sealed class MockupMapService(
    IHttpClientFactory clients,
    IMockupMapGenerator generator,
    IPublicImageService images,
    IMemoryCache cache) : IMockupMapService
{
    internal const string HttpClientName = "MockupMaps";
    internal const int PreviewMaxSide = 800;

    // Measuring only needs the garment's outline, so the mask is fetched this small.
    internal const int MeasureMaxSide = 800;

    // Large enough to select a garment's edge where an arm crosses it; the selection is scaled up from it.
    internal const int ModelPreviewMaxSide = 1600;

    public bool IsAvailable => generator.IsAvailable;

    public Task<PreparedBasePhoto> PrepareAsync(byte[] photo, bool preview = false, CancellationToken cancellationToken = default) =>
        preview ? Task.Run(() => Prepare(photo, preview: true, fabric: false), cancellationToken) : PrepareFullAsync(photo, round: false, cancellationToken);

    public Task<PreparedBasePhoto> PrepareRoundAsync(byte[] photo, CancellationToken cancellationToken = default) =>
        PrepareFullAsync(photo, round: true, cancellationToken);

    // How long what was made ahead is kept: as long as a Printify template job is.
    private static readonly TimeSpan AheadLifetime = TimeSpan.FromHours(1);

    public async Task PrepareAheadAsync(byte[] photo, bool round, CancellationToken cancellationToken = default)
    {
        var key = AheadKey(photo, round);
        // Not cancelled with its caller: another one may be waiting for it.
        var ahead = cache.GetOrCreate(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = AheadLifetime;
            return new Lazy<Task<PreparedBasePhoto>>(() => Task.Run(() => Prepare(photo, preview: false, fabric: !round), CancellationToken.None));
        })!;
        try
        {
            await ahead.Value.WaitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            cache.Remove(key);
            throw;
        }
    }

    private async Task<PreparedBasePhoto> PrepareFullAsync(byte[] photo, bool round, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(AheadKey(photo, round), out Lazy<Task<PreparedBasePhoto>>? ahead) && ahead is not null)
        {
            try
            {
                return await ahead.Value.WaitAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                cache.Remove(AheadKey(photo, round));
            }
        }
        return await Task.Run(() => Prepare(photo, preview: false, fabric: !round), cancellationToken);
    }

    private static string AheadKey(byte[] photo, bool round) =>
        $"prepared-photo:{(round ? "round" : "flat")}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(photo))}";

    private static string KeptPhotoKey(string photoUrl) => $"kept-photo:{photoUrl}";

    public void KeepPhoto(string photoUrl, byte[] photo) => cache.Set(KeptPhotoKey(photoUrl), photo, AheadLifetime);

    private PreparedBasePhoto Prepare(byte[] photo, bool preview, bool fabric)
    {
        var garment = generator.GenerateGarmentMask(photo, preview ? PreviewMaxSide : null);
        var displacement = fabric ? generator.GenerateDisplacementMap(photo) : null;
        return new PreparedBasePhoto(
            garment.MaskPng, displacement,
            new GarmentMaskStats(garment.GarmentCoverage, garment.GarmentLuminance), garment.WidthPx, garment.HeightPx,
            preview ? null : generator.GenerateCutMask(garment.MaskPng));
    }

    public byte[] CurveMap(MockupCurve curve, int width, int height)
    {
        using var map = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgb24>(width, height);
        var (strengthX, strengthY) = (curve.StrengthX, curve.StrengthY);
        // Pixel centers. The sideways shift and the shape of a line's bow are the same all the way down the photo.
        var sideways = new byte[width];
        var bows = new double[width];
        for (var x = 0; x < width; x++)
            (sideways[x], bows[x]) = (Level(curve.ShiftX(x + 0.5) / strengthX), curve.BowAt(x + 0.5));
        map.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                var bow = curve.LineBowAt(y + 0.5);
                // What the bend moves down is looked up from higher up.
                for (var x = 0; x < row.Length; x++)
                    row[x] = new SixLabors.ImageSharp.PixelFormats.Rgb24(sideways[x], Level(-(bow * bows[x]) / strengthY), 128);
            }
        });
        using var stream = new MemoryStream();
        map.Save(stream, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
        return stream.ToArray();
    }

    public async Task<MockupRim?> MakeRimAsync(string maskUrl, MockupCurve curve, string rimMapKey, CancellationToken cancellationToken = default)
    {
        var png = await clients.CreateClient(HttpClientName).GetByteArrayAsync(maskUrl, cancellationToken);
        var (rim, map) = await Task.Run(() =>
        {
            using var mask = ImageMaskOps.LoadPhoto(png);
            var alpha = ImageMaskOps.Pixels(mask).Select(pixel => pixel.A).ToArray();
            var measured = MeasureRim(alpha, mask.Width, mask.Height, curve);
            return (measured, measured is null ? [] : RimMap(measured, mask.Width, mask.Height));
        }, cancellationToken);
        if (rim is not null)
            await UploadAsync(map, rimMapKey, cancellationToken);
        return rim;
    }

    /// <summary>
    /// The rim of a round product, from where its mask ends on either side. The nearer side counts: the other one may
    /// have the handle.
    /// </summary>
    internal static MockupRim? MeasureRim(byte[] alpha, int width, int height, MockupCurve curve)
    {
        const int rows = 25;
        var center = (int)Math.Round(curve.X + curve.Width / 2.0);
        if (center <= 0 || center >= width || curve.Y < 0 || curve.Y + curve.Height > height)
            return null;
        // Measured away from the area's two ends, where a mug may be rounded, and carried on to them in a straight line.
        var measured = Enumerable.Range(0, rows)
            .Select(row => 0.05 + 0.9 * row / (rows - 1))
            .Select(down => (Down: down, Reach: (double)Math.Min(Reach(down, -1), Reach(down, 1))))
            .ToList();
        var (meanDown, meanReach) = (measured.Average(item => item.Down), measured.Average(item => item.Reach));
        var slope = measured.Sum(item => (item.Down - meanDown) * (item.Reach - meanReach))
            / measured.Sum(item => (item.Down - meanDown) * (item.Down - meanDown));
        var rim = new MockupRim(curve, Math.Round(meanReach - slope * meanDown, 1), Math.Round(meanReach + slope * (1 - meanDown), 1));
        return rim.IsValid ? rim : null;

        int Reach(double down, int step)
        {
            var row = (curve.Y + (int)(curve.Height * down)) * width;
            var x = center;
            while (x > 0 && x < width - 1 && alpha[row + x] >= 128)
                x += step;
            return Math.Abs(x - center);
        }
    }

    internal static byte[] RimMap(MockupRim rim, int width, int height)
    {
        using var map = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgb24>(width, height);
        map.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++)
                {
                    var (right, down) = rim.ReadAt(x + 0.5, y + 0.5);
                    row[x] = new SixLabors.ImageSharp.PixelFormats.Rgb24(Level(right), Level(down), 128);
                }
            }
        });
        using var stream = new MemoryStream();
        map.Save(stream, new SixLabors.ImageSharp.Formats.Png.PngEncoder());
        return stream.ToArray();
    }

    // A sheet's URL names all it is made of, so one that is there is never made again.
    public async Task EnsureWrapSheetAsync(string designUrl, string sheetUrl, string sheetKey, int width, int height,
        Func<int, int, IEnumerable<(double X, double Y, double Width, double Height, double Rotation)>> copiesOf, CancellationToken cancellationToken = default)
    {
        var known = $"wrap-sheet:{sheetKey}";
        if (cache.TryGetValue(known, out bool _))
            return;

        var client = clients.CreateClient(HttpClientName);
        using (var request = new HttpRequestMessage(HttpMethod.Head, sheetUrl))
        using (var response = await client.SendAsync(request, cancellationToken))
        {
            if (!response.IsSuccessStatusCode)
            {
                var design = await client.GetByteArrayAsync(designUrl, cancellationToken);
                var png = await Task.Run(() => DrawSheet(design, width, height, copiesOf), cancellationToken);
                await UploadAsync(png, sheetKey, cancellationToken);
            }
        }
        cache.Set(known, true, TimeSpan.FromHours(12));
    }

    internal static byte[] DrawSheet(byte[] designPng, int width, int height,
        Func<int, int, IEnumerable<(double X, double Y, double Width, double Height, double Rotation)>> copiesOf)
    {
        using var design = ImageMaskOps.LoadPhoto(designPng);
        using var sheet = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(width, height);
        // The copies of a pattern are all alike: each size and turn is drawn once.
        var drawn = new Dictionary<(int, int, double), SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>>();
        try
        {
            foreach (var copy in copiesOf(design.Width, design.Height))
            {
                var (copyWidth, copyHeight) = (Math.Max(1, (int)Math.Round(copy.Width)), Math.Max(1, (int)Math.Round(copy.Height)));
                var key = (copyWidth, copyHeight, copy.Rotation);
                if (!drawn.TryGetValue(key, out var picture))
                {
                    drawn[key] = picture = design.Clone(context =>
                    {
                        context.Resize(copyWidth, copyHeight, KnownResamplers.Lanczos3);
                        if (copy.Rotation != 0)
                            context.Rotate((float)copy.Rotation);
                    });
                }
                var at = new SixLabors.ImageSharp.Point((int)Math.Round(copy.X - picture.Width / 2.0), (int)Math.Round(copy.Y - picture.Height / 2.0));
                // A copy that only its corners' room brought here has nothing on the print.
                if (at.X < width && at.Y < height && at.X + picture.Width > 0 && at.Y + picture.Height > 0)
                    sheet.Mutate(context => context.DrawImage(picture, at, 1f));
            }
        }
        finally
        {
            foreach (var picture in drawn.Values)
                picture.Dispose();
        }
        using var stream = new MemoryStream();
        sheet.Save(stream, new SixLabors.ImageSharp.Formats.Png.PngEncoder { CompressionLevel = SixLabors.ImageSharp.Formats.Png.PngCompressionLevel.BestCompression });
        return stream.ToArray();
    }

    private static byte Level(double share) => (byte)Math.Clamp(Math.Round(127.5 + 127.5 * share), 0, 255);

    // A model photo keeps the photo's own background (the person stands in it), so it has no cut mask.
    public Task<PreparedBasePhoto?> PrepareModelPhotoAsync(byte[] photo, byte[]? garmentSelection, GarmentSearch? search = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            // Found automatically at the photo's full size, not taken from the smaller preview.
            var selection = garmentSelection ?? generator.GenerateWornGarmentMask(photo, search: search);
            if (selection is null)
                return null;

            var garment = generator.GenerateGarmentMask(photo, garmentSelection: selection, search: search);
            var displacement = generator.GenerateDisplacementMap(photo, selection, search);
            return (PreparedBasePhoto?)new PreparedBasePhoto(
                garment.MaskPng, displacement,
                new GarmentMaskStats(garment.GarmentCoverage, garment.GarmentLuminance), garment.WidthPx, garment.HeightPx);
        }, cancellationToken);

    public Task<PreparedBasePhoto> PreviewModelPhotoAsync(byte[] photo, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var person = generator.GenerateGarmentMask(photo, ModelPreviewMaxSide);
            var worn = generator.GenerateWornGarmentMask(photo, ModelPreviewMaxSide);
            return new PreparedBasePhoto(
                person.MaskPng, null,
                new GarmentMaskStats(person.GarmentCoverage, person.GarmentLuminance), person.WidthPx, person.HeightPx,
                WornGarmentPng: worn, GarmentCount: worn is null ? null : CountGarments(worn));
        }, cancellationToken);

    // How many separate garments a mask holds: one per person standing apart.
    private static int CountGarments(byte[] maskPng)
    {
        using var mask = ImageMaskOps.LoadPhoto(maskPng);
        using var small = ImageMaskOps.ScaledCopy(mask, MeasureMaxSide);
        var alpha = ImageMaskOps.Pixels(small).Select(pixel => pixel.A).ToArray();
        return ImageMaskOps.MeasureGarments(alpha, small.Width, small.Height).Count;
    }

    // A mask's URL names its version, so what it measures never changes and is kept.
    public async Task<GarmentMeasurement?> MeasureGarmentAsync(string garmentMaskUrl, CancellationToken cancellationToken = default)
    {
        var key = $"garment-measurement:{garmentMaskUrl}";
        if (cache.TryGetValue(key, out Measured? known) && known is not null)
            return known.Value;

        var png = await clients.CreateClient(HttpClientName).GetByteArrayAsync(Limited(garmentMaskUrl, MeasureMaxSide), cancellationToken);
        var measured = await Task.Run(() =>
        {
            using var mask = ImageMaskOps.LoadPhoto(png);
            var alpha = ImageMaskOps.Pixels(mask).Select(pixel => pixel.A).ToArray();
            return ImageMaskOps.MeasureGarment(alpha, mask.Width, mask.Height);
        }, cancellationToken);
        cache.Set(key, new Measured(measured), TimeSpan.FromHours(12));
        return measured;
    }

    private sealed record Measured(GarmentMeasurement? Value);

    public async Task<IReadOnlyList<GarmentMeasurement>> MeasureGarmentsAsync(string garmentMaskUrl, CancellationToken cancellationToken = default)
    {
        var key = $"garment-measurements:{garmentMaskUrl}";
        if (cache.TryGetValue(key, out IReadOnlyList<GarmentMeasurement>? known) && known is not null)
            return known;

        var png = await clients.CreateClient(HttpClientName).GetByteArrayAsync(Limited(garmentMaskUrl, MeasureMaxSide), cancellationToken);
        var measured = await Task.Run(() =>
        {
            using var mask = ImageMaskOps.LoadPhoto(png);
            var alpha = ImageMaskOps.Pixels(mask).Select(pixel => pixel.A).ToArray();
            return ImageMaskOps.MeasureGarments(alpha, mask.Width, mask.Height);
        }, cancellationToken);
        cache.Set(key, measured, TimeSpan.FromHours(12));
        return measured;
    }

    // Both images name their version, so the color read from them never changes and is kept.
    public async Task<string?> MeasureGarmentColorAsync(string photoUrl, string garmentMaskUrl, CancellationToken cancellationToken = default)
    {
        var key = $"garment-color:{photoUrl}|{garmentMaskUrl}";
        if (cache.TryGetValue(key, out MeasuredColor? known) && known is not null)
            return known.Value;

        var client = clients.CreateClient(HttpClientName);
        var photo = await client.GetByteArrayAsync(Limited(AsJpeg(photoUrl), ColorMaxSide), cancellationToken);
        var mask = await client.GetByteArrayAsync(Limited(garmentMaskUrl, ColorMaxSide), cancellationToken);
        var color = await Task.Run(() =>
        {
            using var photoImage = ImageMaskOps.LoadPhoto(photo);
            using var maskImage = ImageMaskOps.LoadPhoto(mask);
            // The two come back scaled alike, give or take a pixel of rounding.
            if (maskImage.Width != photoImage.Width || maskImage.Height != photoImage.Height)
                maskImage.Mutate(c => c.Resize(photoImage.Width, photoImage.Height));
            return ImageMaskOps.GarmentColor(ImageMaskOps.Pixels(photoImage), ImageMaskOps.Pixels(maskImage).Select(pixel => pixel.A).ToArray());
        }, cancellationToken);
        cache.Set(key, new MeasuredColor(color), TimeSpan.FromHours(12));
        return color;
    }

    // A garment's color needs only a few thousand of its pixels.
    internal const int ColorMaxSide = 400;

    private sealed record MeasuredColor(string? Value);

    /// <summary>Asks the CDN for the image scaled down to fit <paramref name="maxSide"/>, keeping its format.</summary>
    internal static string Limited(string url, int maxSide)
    {
        const string marker = "/upload/";
        var index = url.IndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? url : url.Insert(index + marker.Length, $"c_limit,w_{maxSide},h_{maxSide}/");
    }

    public Task<byte[]> DownloadAsync(string baseImageUrl, CancellationToken cancellationToken = default) =>
        cache.TryGetValue(KeptPhotoKey(baseImageUrl), out byte[]? kept) && kept is not null
            ? Task.FromResult(kept)
            : clients.CreateClient(HttpClientName).GetByteArrayAsync(AsJpeg(baseImageUrl), cancellationToken);

    // Quality high enough that the garment's edge and folds come out as in the original.
    internal const int PhotoJpegQuality = 92;

    public Task<byte[]> ToJpegAsync(byte[] photo, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            using var image = ImageMaskOps.LoadPhoto(photo);
            using var stream = new MemoryStream();
            image.Save(stream, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = PhotoJpegQuality });
            return stream.ToArray();
        }, cancellationToken);

    // Sent side by side: none depends on another, and the mask alone is a few MB.
    public Task StoreHelpersAsync(string keyPrefix, PreparedBasePhoto prepared, CancellationToken cancellationToken = default)
    {
        var uploads = new List<Task> { UploadAsync(prepared.MaskPng, MockupRules.GarmentMaskKey(keyPrefix), cancellationToken) };
        if (prepared.DisplacementPng is { } displacement)
            uploads.Add(UploadAsync(displacement, MockupRules.DisplacementMapKey(keyPrefix), cancellationToken));
        if (prepared.CutMaskPng is { } cut)
            uploads.Add(UploadAsync(cut, MockupRules.CutMaskKey(keyPrefix), cancellationToken));
        return Task.WhenAll(uploads);
    }

    public async Task<bool> EnsureCutMaskAsync(string maskUrl, string cutMaskUrl, string cutMaskKey, CancellationToken cancellationToken = default)
    {
        var client = clients.CreateClient(HttpClientName);
        using (var existing = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, cutMaskUrl), cancellationToken))
        {
            if (existing.IsSuccessStatusCode)
                return true;
        }

        var mask = await client.GetByteArrayAsync(maskUrl, cancellationToken);
        var cut = await Task.Run(() => generator.GenerateCutMask(mask), cancellationToken);
        if (cut is null)
            return false;

        await UploadAsync(cut, cutMaskKey, cancellationToken);
        return true;
    }

    /// <summary>
    /// Asks the CDN for a JPEG rendition, so any uploaded format (including AVIF, which the image
    /// library cannot decode) arrives in one it can.
    /// </summary>
    internal static string AsJpeg(string url)
    {
        var lastSlash = url.LastIndexOf('/');
        var dot = url.LastIndexOf('.');
        return dot > lastSlash ? url[..dot] + ".jpg" : url + ".jpg";
    }

    private async Task UploadAsync(byte[] png, string storageKey, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(png);
        await images.UploadImageAsync(new UploadFileDto($"{Guid.NewGuid():N}.png", "image/png", stream.Length, stream), storageKey, cancellationToken);
    }
}
