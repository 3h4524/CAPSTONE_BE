using APCS.Application.Features.Rag.Dtos;

namespace APCS.Application.Abstractions.Rag;

public interface IRagService
{
    Task<Guid> IngestAsync(RagIngestRequest request, CancellationToken cancellationToken = default);
    Task<RagIngestResponse> IngestWithOutcomeAsync(RagIngestRequest request, CancellationToken cancellationToken = default);
    Task ProcessIngestAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RagSearchResultDto>> SearchAsync(RagSearchRequest request, CancellationToken cancellationToken = default);
    Task<RagSearchDiagnosticsDto> SearchWithDiagnosticsAsync(RagSearchRequest request, CancellationToken cancellationToken = default);
    Task<RagEvaluationResponse> EvaluateAsync(RagEvaluationRequest request, CancellationToken cancellationToken = default);

    /// <summary>Ready listing documents with their niche and ingested text, for building known-item benchmark cases.</summary>
    Task<IReadOnlyList<RagKnownItemSource>> GetKnownItemSourcesAsync(CancellationToken cancellationToken = default);
    Task<RagCorpusHealthResponse> GetCorpusHealthAsync(string? contentType, int staleDays = 30, CancellationToken cancellationToken = default);
    Task<RagReingestResponse> ReingestAsync(RagReingestRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RagAdminDocumentDto>> GetAdminDocumentsAsync(string? status, string? sourceId, CancellationToken cancellationToken = default);
    Task<RagAdminDocumentDetailDto?> GetAdminDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<bool> ActivateDocumentAsync(Guid documentId, CancellationToken cancellationToken = default);
    Task<RagVideoExperienceDto?> SetVideoExperienceStatusAsync(Guid documentId, Guid ownerId, string status,
        CancellationToken cancellationToken = default);
    Task<RagVideoExperienceDto?> GetVideoExperienceAsync(Guid documentId, Guid ownerId,
        CancellationToken cancellationToken = default);
    Task<RagVideoExperienceDto?> ReviseVideoExperienceAsync(Guid documentId, Guid ownerId, string content,
        CancellationToken cancellationToken = default);
}
