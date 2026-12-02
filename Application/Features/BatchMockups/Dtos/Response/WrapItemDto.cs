namespace APCS.Application.Features.BatchMockups.Dtos.Response;

/// <summary>
/// A copy of the design on the print of a round product laid flat: the box it is fitted into and centered in, as shares of
/// the print's width and height, and the degrees it is turned about the box's center.
/// </summary>
/// <param name="Pattern">Repeats the copy over the whole print; null prints it once.</param>
public sealed record WrapItemDto(double X, double Y, double Width, double Height, double Rotation = 0, WrapPatternDto? Pattern = null);

/// <summary>How a copy of the design is repeated over a print.</summary>
/// <param name="Kind">"grid", "brick_horizontal" (every other row moved half a step) or "brick_vertical" (every other column).</param>
/// <param name="SpacingX">The gap between two copies side by side, as a share of the design's width.</param>
/// <param name="SpacingY">The gap between two copies one above the other, as a share of its height.</param>
public sealed record WrapPatternDto(string Kind, double SpacingX = 0, double SpacingY = 0);
