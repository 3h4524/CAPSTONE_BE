namespace APCS.Application.Features.Batches;

/// <summary>How a person is shown with a product.</summary>
public enum PersonUse
{
    /// <summary>On their body, in place of the top they wear: a T-shirt, a hoodie.</summary>
    Worn,

    /// <summary>Carried by its handles, without changing what they wear: a tote bag.</summary>
    Carried,

    /// <summary>Not shown on a person: a mug, a poster, a phone case.</summary>
    None
}

/// <summary>What sets a product type apart where a feature would otherwise take every product for a garment.</summary>
public static class ProductTraits
{
    /// <summary>
    /// How a person is shown with this product. Only the types known not to go on a person are <see cref="PersonUse.None"/>:
    /// a type this list does not know is taken for a garment, as every product was before there were others.
    /// </summary>
    public static PersonUse PersonUseOf(string? productType) => productType?.Trim().ToLowerInvariant() switch
    {
        "tote_bag" => PersonUse.Carried,
        "mug" or "poster" or "phone_case" => PersonUse.None,
        _ => PersonUse.Worn
    };

    /// <summary>Whether a model photo can be made of this product: a person wears it or carries it.</summary>
    public static bool GoesOnAPerson(string? productType) => PersonUseOf(productType) != PersonUse.None;

    /// <summary>Why a product nobody wears or carries has no model photo, worded to stand on its own or after a name.</summary>
    public static string NotOnAPersonMessage(string productType) =>
        $"a {ProductLines.TypeLabel(productType).ToLowerInvariant()} is not worn or carried by a person, so it gets no model photo.";
}
