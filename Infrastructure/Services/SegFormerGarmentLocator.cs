using APCS.Application.Abstractions.Storage;
using APCS.Application.Features.Workflows;
using APCS.Domain.Entities;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace APCS.Infrastructure.Services;

/// <summary>
/// Finds the garment in an approved image with the clothes model (SegFormer), and the print on it, for the opening crop
/// of an AI scene (<see cref="AiOpeningCrop"/>). An image is looked at once: both boxes are remembered by its content
/// hash, so planning a preview and then the run gives the same crop.
/// </summary>
internal sealed class SegFormerGarmentLocator(IClothesSegmenter clothes, IMediaStorage storage, IHttpClientFactory clients,
    IMemoryCache cache, ILogger<SegFormerGarmentLocator> logger) : IGarmentLocator
{
    private const int MaxSourceBytes = 20_000_000;

    /// <summary>The longest side of the grid the garment is read on; the model itself answers at 128 x 128.</summary>
    private const int GridLongSide = 256;

    /// <summary>How likely (0..255) a cell must be the garment to count.</summary>
    private const byte GarmentThreshold = 128;

    /// <summary>
    /// How likely (0..255) a cell must be the garment to be searched for print: lower than <see cref="GarmentThreshold"/>,
    /// since the model is less sure of printed cells than of plain fabric.
    /// </summary>
    private const byte PrintSearchThreshold = 64;

    /// <summary>Less garment than this share of the image is noise, not a garment.</summary>
    private const double MinimumGarmentShare = 0.01;

    /// <summary>The share of garment cells left out on each side, so a stray patch does not stretch the box.</summary>
    private const double OutlierShare = 0.02;

    /// <summary>
    /// How far (RGB distance, 0..441) a cell's color must be from the fabric's own color to be print. Folds and soft
    /// highlights on the fabric stay closer than this.
    /// </summary>
    private const double PrintColorDistance = 48;

    /// <summary>Less print than this share of the garment is no print: a plain garment.</summary>
    private const double MinimumPrintShare = 0.003;

    /// <summary>More "print" than this share of the garment means the fabric color could not be told apart from it.</summary>
    private const double MaximumPrintShare = 0.6;

    /// <summary>
    /// A row or column belongs to the print when it holds at least this share of the fullest row or column's print cells,
    /// so folds and highlights scattered over the fabric do not stretch the box.
    /// </summary>
    private const double PrintLineShare = 0.15;

    private static readonly TimeSpan Remembered = TimeSpan.FromHours(6);

    public async Task<Region?> LocateAsync(MockupImage image, WornGarment garment, CancellationToken cancellationToken) =>
        (await LayoutAsync(image, garment, cancellationToken))?.Garment;

    public async Task<Region?> LocateArtworkAsync(MockupImage image, WornGarment garment, CancellationToken cancellationToken) =>
        (await LayoutAsync(image, garment, cancellationToken))?.Artwork;

    /// <summary>The garment and its print found in one image.</summary>
    private sealed record Layout(Region? Garment, Region? Artwork);

    private async Task<Layout?> LayoutAsync(MockupImage image, WornGarment garment, CancellationToken cancellationToken)
    {
        if (!clothes.IsAvailable || string.IsNullOrWhiteSpace(image.ContentHash)) return null;
        var key = $"garment-layout:{image.ContentHash}:{garment}";
        if (cache.TryGetValue(key, out Layout? known)) return known;

        Layout layout;
        try
        {
            var url = storage.SignRead(image.StorageKey, "image", image.StorageVersion);
            using var response = await clients.CreateClient("PrivateMedia")
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxSourceBytes) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length > MaxSourceBytes) return null;

            using var photo = Image.Load<Rgba32>(bytes);
            var scale = (double)GridLongSide / Math.Max(photo.Width, photo.Height);
            var width = Math.Max(1, (int)Math.Round(photo.Width * scale));
            var height = Math.Max(1, (int)Math.Round(photo.Height * scale));
            var mask = clothes.Garment(photo, width, height, garment);
            using var grid = photo.Clone(context => context.Resize(width, height));
            var colors = new Rgba32[width * height];
            grid.CopyPixelDataTo(colors);
            layout = new(Box(mask, width, height), PrintBox(mask, colors, width, height));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Not remembered: a download that failed is tried again by the next planning.
            logger.LogWarning(ex, "The garment in image {Image} could not be found; its AI scene opens on the whole image.", image.Id);
            return null;
        }

        cache.Set(key, layout, Remembered);
        return layout;
    }

    /// <summary>The box (shares of the grid) around the garment cells of <paramref name="mask"/>, or null with too few.</summary>
    internal static Region? Box(byte[]? mask, int width, int height)
    {
        if (mask is null || width <= 0 || height <= 0 || mask.Length != width * height) return null;
        var columns = new List<int>();
        var rows = new List<int>();
        for (var index = 0; index < mask.Length; index++)
        {
            if (mask[index] < GarmentThreshold) continue;
            columns.Add(index % width);
            rows.Add(index / width);
        }
        if (columns.Count < MinimumGarmentShare * mask.Length) return null;

        columns.Sort();
        rows.Sort();
        var skip = (int)Math.Floor(columns.Count * OutlierShare);
        var (left, right) = (columns[skip], columns[columns.Count - 1 - skip]);
        var (top, bottom) = (rows[skip], rows[rows.Count - 1 - skip]);
        return new Region((double)left / width, (double)top / height,
            (double)(right + 1 - left) / width, (double)(bottom + 1 - top) / height);
    }

    /// <summary>
    /// The box (shares of the grid) around the print on the garment: the garment cells whose color is far from the
    /// fabric's own (the median color of the garment), kept to the rows and columns dense with them. Null when the
    /// garment is plain, too small, or mostly "print" (the fabric color could not be found).
    /// </summary>
    internal static Region? PrintBox(byte[]? mask, Rgba32[] colors, int width, int height)
    {
        if (mask is null || width <= 0 || height <= 0 || mask.Length != width * height || colors.Length != mask.Length)
            return null;

        var red = new int[256];
        var green = new int[256];
        var blue = new int[256];
        var garmentCells = 0;
        for (var index = 0; index < mask.Length; index++)
        {
            if (mask[index] < PrintSearchThreshold) continue;
            garmentCells++;
            red[colors[index].R]++;
            green[colors[index].G]++;
            blue[colors[index].B]++;
        }
        if (garmentCells < MinimumGarmentShare * mask.Length) return null;
        var (fabricRed, fabricGreen, fabricBlue) = (Median(red, garmentCells), Median(green, garmentCells), Median(blue, garmentCells));

        var rowCounts = new int[height];
        var columnCounts = new int[width];
        var printCells = 0;
        for (var index = 0; index < mask.Length; index++)
        {
            if (mask[index] < PrintSearchThreshold) continue;
            var color = colors[index];
            double dr = color.R - fabricRed, dg = color.G - fabricGreen, db = color.B - fabricBlue;
            if (Math.Sqrt(dr * dr + dg * dg + db * db) <= PrintColorDistance) continue;
            printCells++;
            rowCounts[index / width]++;
            columnCounts[index % width]++;
        }
        if (printCells < MinimumPrintShare * garmentCells || printCells > MaximumPrintShare * garmentCells) return null;

        var (top, bottom) = DenseSpan(rowCounts);
        var (left, right) = DenseSpan(columnCounts);
        return new Region((double)left / width, (double)top / height,
            (double)(right + 1 - left) / width, (double)(bottom + 1 - top) / height);
    }

    private static int Median(int[] histogram, int count)
    {
        var half = count / 2;
        for (int value = 0, seen = 0; value < histogram.Length; value++)
        {
            seen += histogram[value];
            if (seen > half) return value;
        }
        return histogram.Length - 1;
    }

    /// <summary>The first and last line holding at least <see cref="PrintLineShare"/> of the fullest line's count.</summary>
    private static (int First, int Last) DenseSpan(int[] counts)
    {
        var floor = Math.Max(1, counts.Max() * PrintLineShare);
        var first = Array.FindIndex(counts, count => count >= floor);
        var last = Array.FindLastIndex(counts, count => count >= floor);
        return (first, last);
    }
}
