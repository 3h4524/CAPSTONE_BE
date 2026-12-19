namespace APCS.Application.Features.Rag.Dtos;

public sealed record RagIngestResponse(Guid DocumentId, string Status, bool AlreadyExists);
