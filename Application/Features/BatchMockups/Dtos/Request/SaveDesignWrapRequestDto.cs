using APCS.Application.Features.BatchMockups.Dtos.Response;

namespace APCS.Application.Features.BatchMockups.Dtos.Request;

/// <summary>Arranges one design of a job on a round product's print, apart from the job's arrangement.</summary>
/// <param name="DesignImageId">The design.</param>
/// <param name="MockupTemplateId">The round product's template (not one of its other photos).</param>
/// <param name="Items">The copies of the design; null goes back to the job's arrangement.</param>
public sealed record SaveDesignWrapRequestDto(Guid DesignImageId, Guid MockupTemplateId, IReadOnlyList<WrapItemDto>? Items);
