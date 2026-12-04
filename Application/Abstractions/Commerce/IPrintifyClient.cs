namespace APCS.Application.Abstractions.Commerce;

/// <summary>A store in the seller's Printify account; <c>SalesChannel</c> is <c>etsy</c> for one linked to Etsy.</summary>
public sealed record PrintifyShop(long Id, string Title, string SalesChannel);

/// <summary>A product type of the Printify catalog, such as a Gildan 64000 T-shirt.</summary>
/// <param name="ImageUrl">Its first picture.</param>
/// <param name="ImageUrls">Its first pictures, to look closer at it before choosing it.</param>
public sealed record PrintifyBlueprint(long Id, string Title, string Brand, string Model, string? ImageUrl, IReadOnlyList<string>? ImageUrls = null);

/// <summary>A print provider (a print shop) with where it ships from.</summary>
public sealed record PrintifyProvider(long Id, string Title, string? Country, string? Region);

/// <summary>A color and size combination a provider makes for a blueprint.</summary>
public sealed record PrintifyCatalogVariant(long Id, string Title, string? Color, string? Size, IReadOnlyList<PrintifyPlaceholder> Placeholders);

/// <summary>A print area of a variant (<c>front</c>, <c>back</c>…) and its size in pixels.</summary>
/// <param name="DecorationMethod">
/// How the provider puts a design there, as Printify says: <c>dtf</c>, <c>dtg</c>, <c>embroidery</c>… A cap can have both a
/// printed and an embroidered front, and the names do not tell which (<c>front</c> is embroidered on one provider and
/// printed on another).
/// </param>
public sealed record PrintifyPlaceholder(string Position, int Width, int Height, string? DecorationMethod = null)
{
    /// <summary>Whether the design is stitched there: by its decoration method, else by a name saying so.</summary>
    public bool IsEmbroidery => DecorationMethod is { Length: > 0 } method
        ? method.Equals("embroidery", StringComparison.OrdinalIgnoreCase)
        : Position.Contains("embroidery", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A provider's shipping rate for some variants to some countries, in cents.</summary>
public sealed record PrintifyShippingRate(IReadOnlyList<long> VariantIds, IReadOnlyList<string> Countries, long FirstItemCents, long AdditionalItemCents, string Currency);

public sealed record PrintifyUploadedImage(string Id, int Width, int Height);

/// <summary>A variant of a new product: its retail price in cents and whether it is sold.</summary>
public sealed record PrintifyVariantPrice(long Id, long PriceCents, bool IsEnabled);

/// <summary>The design printed in one more print area of a product, such as <c>back</c> or <c>left_sleeve</c>.</summary>
/// <param name="Scale">The design's width relative to the print area's width; 1 fills it.</param>
/// <param name="X">The design's center across the print area (0–1).</param>
/// <param name="Y">The design's center down the print area (0–1).</param>
public sealed record PrintifyPlacement(string Position, double Scale, double X, double Y, int Angle = 0);

/// <summary>A product to create: one design on a print area of every chosen variant, and on any further areas given.</summary>
/// <param name="Scale">The design's width relative to the print area's width; 1 fills it.</param>
/// <param name="X">The design's center across the print area (0–1).</param>
/// <param name="Y">The design's center down the print area (0–1).</param>
/// <param name="MorePlacements">The same design in other print areas (the back, a sleeve), each placed on its own.</param>
/// <param name="Angle">Whole degrees the design is turned clockwise about its center.</param>
public sealed record PrintifyNewProduct(
    string Title,
    string Description,
    IReadOnlyList<string> Tags,
    long BlueprintId,
    long PrintProviderId,
    IReadOnlyList<PrintifyVariantPrice> Variants,
    string ImageId,
    string Position,
    double Scale,
    double X = 0.5,
    double Y = 0.5,
    IReadOnlyList<PrintifyPlacement>? MorePlacements = null,
    int Angle = 0);

/// <summary>
/// A throwaway product printing one image, centered and filling the area, on several print areas (<c>front</c>,
/// <c>back</c>…) of every variant: what its mock-ups show is where Printify prints.
/// </summary>
public sealed record PrintifyProbeProduct(
    string Title,
    long BlueprintId,
    long PrintProviderId,
    IReadOnlyList<long> VariantIds,
    string ImageId,
    IReadOnlyList<string> Positions,
    double X = 0.5,
    double Scale = 1);

/// <summary>
/// A mock-up photo of a product: <c>Src</c> is its URL, <c>VariantIds</c> the product variants it shows and
/// <c>Position</c> the print area it faces, as Printify says.
/// </summary>
public sealed record PrintifyProductImage(string Src, IReadOnlyList<long> VariantIds, string? Position, bool IsDefault);

/// <summary>A product variant with what Printify charges (<c>CostCents</c>) and what the buyer pays (<c>PriceCents</c>).</summary>
public sealed record PrintifyProductVariant(long Id, string Title, long CostCents, long PriceCents, bool IsEnabled, bool IsAvailable);

/// <summary>
/// A product in a Printify store. <c>ExternalId</c> is the listing on the sales channel (the Etsy listing id)
/// once publishing finished; <c>IsLocked</c> is true while Printify is publishing it.
/// </summary>
public sealed record PrintifyProduct(
    string Id,
    string Title,
    bool IsLocked,
    string? ExternalId,
    string? ExternalHandle,
    IReadOnlyList<PrintifyProductVariant> Variants,
    IReadOnlyList<string> ImageUrls,
    IReadOnlyList<PrintifyProductImage>? Images = null);

public enum PrintifyFailureKind
{
    /// <summary>The token was revoked or expired: the seller must paste a new one.</summary>
    Unauthorized,
    /// <summary>Printify limited the request rate; retry later.</summary>
    RateLimited,
    /// <summary>Printify refused the request, with a reason worth showing (a low-quality image, a disabled variant…).</summary>
    Rejected,
    /// <summary>Printify could not be reached or failed.</summary>
    Unavailable,
}

public sealed class PrintifyApiException(PrintifyFailureKind kind, string message, string? reason = null) : Exception(message)
{
    public PrintifyFailureKind Kind { get; } = kind;

    /// <summary>Printify's explanation of a refused request, safe to show the seller.</summary>
    public string? Reason { get; } = reason;
}

/// <summary>
/// The Printify API with a seller's personal access token. Printify publishes a product to the Etsy store linked
/// to it; that listing is the one Printify fulfils orders for.
/// </summary>
public interface IPrintifyClient
{
    Task<IReadOnlyList<PrintifyShop>> GetShopsAsync(string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<PrintifyBlueprint>> GetBlueprintsAsync(string token, CancellationToken cancellationToken);

    /// <summary>Every print provider of the catalog, with its location.</summary>
    Task<IReadOnlyList<PrintifyProvider>> GetProvidersAsync(string token, CancellationToken cancellationToken);

    /// <summary>The providers that make <paramref name="blueprintId"/>; only id and title are filled.</summary>
    Task<IReadOnlyList<PrintifyProvider>> GetBlueprintProvidersAsync(string token, long blueprintId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PrintifyCatalogVariant>> GetVariantsAsync(string token, long blueprintId, long providerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PrintifyShippingRate>> GetShippingAsync(string token, long blueprintId, long providerId, CancellationToken cancellationToken);

    /// <summary>Printify fetches the image from <paramref name="sourceUrl"/>, the recommended way for large files.</summary>
    Task<PrintifyUploadedImage> UploadImageAsync(string token, string fileName, string sourceUrl, CancellationToken cancellationToken);

    /// <summary>Uploads an image sent with the request, for a small file that has no public URL.</summary>
    Task<PrintifyUploadedImage> UploadImageContentsAsync(string token, string fileName, byte[] contents, CancellationToken cancellationToken);

    Task<PrintifyProduct> CreateProductAsync(string token, long shopId, PrintifyNewProduct product, CancellationToken cancellationToken);

    /// <summary>Creates an unpublished product only to read its mock-ups; delete it with <see cref="DeleteProductAsync"/>.</summary>
    Task<PrintifyProduct> CreateProbeProductAsync(string token, long shopId, PrintifyProbeProduct product, CancellationToken cancellationToken);

    Task DeleteProductAsync(string token, long shopId, string productId, CancellationToken cancellationToken);

    Task<PrintifyProduct> GetProductAsync(string token, long shopId, string productId, CancellationToken cancellationToken);

    Task<PrintifyProduct> UpdatePricesAsync(string token, long shopId, string productId, IReadOnlyList<PrintifyVariantPrice> variants, CancellationToken cancellationToken);

    /// <summary>Changes only the product's title, description and tags.</summary>
    Task<PrintifyProduct> UpdateTextAsync(string token, long shopId, string productId, string title, string description, IReadOnlyList<string> tags, CancellationToken cancellationToken);

    /// <summary>Asks Printify to publish the product to the store's sales channel; it finishes in the background.</summary>
    Task PublishAsync(string token, long shopId, string productId, CancellationToken cancellationToken);

    /// <summary>
    /// Asks Printify to pass only the product's title, description and tags on to its listing in the store's sales
    /// channel; the listing's photos, variants and prices stay as they are there.
    /// </summary>
    Task PublishTextAsync(string token, long shopId, string productId, CancellationToken cancellationToken);
}
