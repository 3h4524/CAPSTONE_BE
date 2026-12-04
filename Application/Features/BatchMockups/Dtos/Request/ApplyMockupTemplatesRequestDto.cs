using APCS.Application.Features.BatchMockups.Dtos.Response;

namespace APCS.Application.Features.BatchMockups.Dtos.Request;

/// <summary>Applies mock-up templates to a batch.</summary>
/// <param name="TemplateIds">The selected template ids, between 1 and 5 distinct values.</param>
/// <param name="GarmentColors">Up to 5 '#RRGGBB' garment colors shared by every recolorable template that has none of its own.</param>
/// <param name="TemplateColors">
/// Garment colors chosen per template (up to 5 each, '#RRGGBB'), keyed by template id. A recolorable template that
/// appears here is made in these colors only; one that does not falls back to <paramref name="GarmentColors"/>.
/// </param>
/// <param name="TemplateBackgrounds">
/// The '#RRGGBB' backgrounds chosen per template, keyed by template id and then by the garment color they go with
/// ('#RRGGBB', or "default" for every color that has none of its own). A mock-up with a background has its garment
/// lifted onto that color; any other keeps its photo's background.
/// </param>
/// <param name="AreaSources">
/// What is printed in the print areas of the selected templates, keyed by template id and then area key. An area
/// not listed prints its template's default: the main area the mock-up's design, the others nothing.
/// </param>
/// <param name="TemplatePlacements">
/// Where this job puts the design on the main print area of the selected templates and of their other sides, keyed by
/// the id of the template or of the side. One not listed uses its own print area; one of any other template is left out.
/// </param>
/// <param name="TemplateWraps">
/// How this job arranges the design on the print of a round product laid flat, keyed by template id. One not listed has it
/// on both sides of the handle, or on all the places its template has.
/// </param>
public sealed record ApplyMockupTemplatesRequestDto(
    IReadOnlyList<Guid> TemplateIds,
    IReadOnlyList<string>? GarmentColors = null,
    IReadOnlyDictionary<Guid, IReadOnlyList<string>>? TemplateColors = null,
    IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, string>>? TemplateBackgrounds = null,
    IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, MockupAreaSourceDto>>? AreaSources = null,
    IReadOnlyDictionary<Guid, MockupTemplatePlacementDto>? TemplatePlacements = null,
    IReadOnlyDictionary<Guid, IReadOnlyList<WrapItemDto>>? TemplateWraps = null);
