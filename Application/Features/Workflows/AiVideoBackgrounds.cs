namespace APCS.Application.Features.Workflows;

/// <summary>
/// A location the reference-to-video scenes of a video are filmed in. Its image is sent after the product as reference
/// image 2, and its words tell the model what that image shows, so the model does not guess the place, its light or which
/// image is the product. The words avoid stillness and wind terms ("still", "steady", "breeze", "sway"): next to a
/// garment shot the Lite model read them literally and kept the garment rigid or shook it.
/// </summary>
/// <param name="Category">How the picker groups it: "studio", "interior" or "outdoor".</param>
/// <param name="Setting">A short noun phrase for the place, used inside the shot's own sentences ("filmed in …").</param>
/// <param name="Location">What reference image 2 shows: the layout, materials, colors and light of the empty place.</param>
/// <param name="Lighting">The light the product receives in this place, as a full sentence.</param>
/// <param name="Backdrop">How the place looks behind a close-up of the fabric, as a short phrase.</param>
/// <param name="Note">A rule only this place needs (clothes on a shop's racks, a dark studio), or null.</param>
public sealed record AiVideoBackgroundDefinition(string Code, string Name, string Description, string Category, string Setting,
    string Location, string Lighting, string Backdrop, string? Note = null)
{
    private const string Delivery = "https://res.cloudinary.com/v05yzogx/image/upload/";

    /// <summary>The image sent to the video model: a JPEG at most 1536 pixels wide (about 1 MB), in the image's own 3:4 ratio.</summary>
    public string ImageUrl => $"{Delivery}c_limit,w_1536,q_90/video-backgrounds/{Code}.jpg";

    /// <summary>The small image the background picker shows.</summary>
    public string ThumbnailUrl => $"{Delivery}c_fill,w_360,h_480,q_auto,f_auto/video-backgrounds/{Code}.jpg";

    /// <summary>The larger image the background picker shows for the selected background.</summary>
    public string PreviewUrl => $"{Delivery}c_limit,w_900,q_auto,f_auto/video-backgrounds/{Code}.jpg";
}

/// <summary>One background as the background picker lists it.</summary>
public sealed record AiVideoBackgroundItem(string Code, string Name, string Description, string Category, string ThumbnailUrl,
    string PreviewUrl);

/// <summary>The backgrounds a seller can choose, the one used when none is chosen, and the templates that use one.</summary>
public sealed record AiVideoBackgroundCatalog(string DefaultCode, IReadOnlyList<string> TemplateCodes,
    IReadOnlyList<AiVideoBackgroundItem> Backgrounds);

/// <summary>
/// The code-owned background catalog. The images are public Cloudinary images under <c>video-backgrounds/</c>; a
/// background chosen for a Generate Video node (<see cref="GenerateVideoConfig.AiBackgroundCode"/>) applies to every
/// scene whose template is made by reference-to-video (<see cref="AiVideoPromptCompiler.UsesReferenceImage"/>).
/// </summary>
public static class AiVideoBackgrounds
{
    public const string DefaultCode = "white_cyclorama";

    public static readonly IReadOnlyList<AiVideoBackgroundDefinition> All =
    [
        new(DefaultCode, "White Cyclorama", "A seamless, bright white studio: clean and distraction-free.", "studio",
            "a seamless white cyclorama photo studio",
            "an empty photo studio with a seamless white cyclorama: the white floor curves smoothly up into the white back wall with no corner or horizon line.",
            "Soft, even white studio light comes from the front and above, with only a faint, soft shadow beneath the product.",
            "a clean, bright, softly blurred white"),
        new("beige_arch_studio", "Beige Arch Studio", "A warm plaster room with a rounded archway and afternoon sunlight.", "studio",
            "a warm beige plaster room with a rounded archway",
            "an empty room with warm beige plaster walls, a light oak floor and a tall rounded archway in the back wall; warm afternoon sunlight from a window on the left casts soft diagonal patches of light on the walls and floor.",
            "Warm afternoon sunlight from the left gives the product a soft warm highlight on its left side and gentle shadows on its right.",
            "softly blurred warm beige plaster with a soft patch of sunlight"),
        new("boutique_showroom", "Boutique Showroom", "The aisle of a minimal fashion store, with clothing racks and warm spotlights.", "interior",
            "a minimal fashion boutique",
            "the empty aisle of a minimal fashion boutique: a polished warm-beige floor, beige walls with black panels, black clothing racks along both sides and warm ceiling spotlights, all softly blurred.",
            "Warm, soft light from the ceiling spotlights lights the product from the front and above.",
            "a softly blurred warm-beige shop interior with dark racks",
            "The clothes on the racks belong to the shop: they stay blurred at the sides and never touch or replace the featured product."),
        new("brick_alley", "Brick Alley", "A narrow urban alley between red-brick buildings, in soft overcast daylight.", "outdoor",
            "a narrow red-brick city alley",
            "an empty, narrow alley between tall red-brick buildings, with dark damp asphalt, black drainpipes and a metal fire escape, running straight away to a bright opening under an overcast sky.",
            "Soft, diffused overcast daylight comes from above, with cool, neutral tones and gentle shadows.",
            "softly blurred red-brown brick"),
        new("city_street_golden_hour", "City Street Golden Hour", "A modern shopping street at sunset, with a warm golden backlight.", "outdoor",
            "a modern city shopping street at golden hour",
            "an empty pedestrian street of pale stone slabs between modern glass shopfronts lined with potted plants, running away toward a low golden sun, with blurred trees and buildings in the distance.",
            "Warm golden-hour sunlight from behind adds a soft golden rim to the product's edges, while soft front light keeps its colors and design clearly visible.",
            "softly blurred warm golden street light"),
        new("concrete_alcove", "Concrete Alcove", "A calm, grey microcement room with a deep wall alcove.", "studio",
            "a calm grey concrete room with a deep wall alcove",
            "an empty, minimalist room of smooth light-grey microcement walls and floor, with a large, deep rectangular alcove in the back wall and a tall window at the far left.",
            "Soft, cool, diffused daylight from the left lights the product evenly, with gentle shadows on its right.",
            "softly blurred smooth light-grey concrete"),
        new("dark_spotlight_studio", "Dark Spotlight Studio", "A dark studio lit by one dramatic overhead spotlight.", "studio",
            "a dark studio under a single overhead spotlight",
            "a dark, empty studio with a charcoal-black backdrop and floor; a single spotlight shines straight down through a faint haze onto a bright oval pool of light, and the edges fade into black.",
            "The overhead spotlight lights the product fully, keeping its colors and design bright and easy to read, while the space around it falls into darkness.",
            "soft, dark charcoal fading into black",
            "The product is always inside the spotlight, never in the dark."),
        new("minimal_cafe", "Minimal Café", "A bright, minimalist café with light-wood furniture and green plants.", "interior",
            "a bright, minimalist café",
            "an empty, bright minimalist café with white walls, tall windows on the left, light-wood tables and chairs, potted green plants and a white counter with an espresso machine at the back.",
            "Soft, bright daylight from the windows on the left lights the product evenly, with gentle shadows.",
            "a softly blurred bright white café interior"),
        new("minimal_living_room", "Minimal Living Room", "A calm, bright room corner with a white plaster wall, an oak bookshelf with plants and a black chair.", "interior",
            "a calm, minimalist living room",
            "an empty, minimalist room corner with a smooth off-white plaster wall and a light oak plank floor, a tall oak bookshelf with books and a trailing green plant on the left, and a black upholstered chair on the right; soft daylight comes in from the right.",
            "Soft, natural daylight from the right lights the product gently, with soft shadows on its left.",
            "a softly blurred off-white plaster wall"),
        new("luxury_boutique", "Luxury Boutique", "An upscale fashion boutique with marble walls, framed photographs, shirt racks and warm recessed lights.", "interior",
            "an upscale marble fashion boutique",
            "the empty aisle of an upscale fashion boutique: pale marble walls with framed black-and-white photographs on the left, a rack of white, beige and navy shirts, a dark wood display table with white hydrangeas on the right, glass partitions and backlit mirrors at the back, a warm recessed-light ceiling and a polished marble floor.",
            "Warm, soft light from the recessed ceiling falls on the product from the front and above, with gentle warm highlights.",
            "a softly blurred warm marble boutique interior",
            "The shirts on the rack and the framed photographs belong to the shop: they stay at the sides of the background and never touch or replace the featured product."),
        new("park_greenery", "Park Greenery", "A shaded park path under tall green trees, with soft filtered sunlight.", "outdoor",
            "a green park path under tall trees",
            "an empty park path of pale stone slabs running away under a canopy of tall green trees, with lush shrubs on both sides and soft sunlight filtering through the leaves.",
            "Soft daylight filtered through the trees lights the product gently, with no harsh shadows.",
            "softly blurred green leaves and sunlight"),
        new("seaside_boardwalk", "Seaside Boardwalk", "A sunny wooden boardwalk over a turquoise sea, with palm trees.", "outdoor",
            "a sunny wooden boardwalk by a turquoise sea",
            "a weathered light-grey wooden boardwalk running out toward a calm turquoise sea, with a wooden railing on the right and palm trees in the distance, under a clear blue sky.",
            "Bright, clear midday sunlight lights the product crisply from above and the front, with soft, short shadows.",
            "softly blurred blue sky and turquoise sea")
    ];

    /// <summary>The background used when a video's node has none chosen.</summary>
    public static AiVideoBackgroundDefinition Default => All[0];

    /// <summary>The background with <paramref name="code"/>, the default for none, or null for a code no longer offered.</summary>
    public static AiVideoBackgroundDefinition? Resolve(string? code) => string.IsNullOrWhiteSpace(code)
        ? Default
        : All.FirstOrDefault(item => string.Equals(item.Code, code, StringComparison.Ordinal));

    /// <summary>The catalog the background picker reads.</summary>
    public static AiVideoBackgroundCatalog Catalog() => new(DefaultCode, AiVideoPromptCompiler.ReferenceTemplateCodes,
        All.Select(item => new AiVideoBackgroundItem(item.Code, item.Name, item.Description, item.Category, item.ThumbnailUrl, item.PreviewUrl)).ToArray());
}
