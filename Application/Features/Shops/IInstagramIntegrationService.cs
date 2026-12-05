using APCS.Application.Features.Shops.Dtos.Request;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Common.Models;

namespace APCS.Application.Features.Shops;

/// <summary>Provides the active per-user Instagram credential needed by later publishing code.</summary>
public interface IInstagramConnectionService
{
    Task<Result<InstagramActiveConnection>> GetActiveConnectionAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<Result> MarkNeedsReconnectAsync(
        Guid userId,
        string instagramAccountId,
        CancellationToken cancellationToken = default);
}

/// <summary>Manages per-user Instagram connections and their compatibility operations.</summary>
public interface IInstagramIntegrationService : IInstagramConnectionService
{
    Task<Result<string>> GetConnectUrlAsync(CancellationToken cancellationToken = default);

    Task<Result<StartInstagramConnectionResponse>> StartOAuthAsync(CancellationToken cancellationToken = default);

    Task<CompleteInstagramConnectionResponse> CompleteOAuthAsync(
        string? code,
        string? state,
        string? error,
        CancellationToken cancellationToken = default);

    Task<Result<InstagramPendingSelectionResponse>> GetPendingSelectionAsync(
        string selectionId,
        CancellationToken cancellationToken = default);

    Task<Result<InstagramIntegrationResponse>> SelectPendingAccountAsync(
        string selectionId,
        SelectInstagramAccountRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<InstagramIntegrationResponse>>> ListAsync(CancellationToken cancellationToken = default);

    Task<Result<InstagramIntegrationResponse>> ConnectAsync(
        ConnectInstagramRequest request,
        CancellationToken cancellationToken = default);

    Task<Result> ShareAsync(
        Guid integrationId,
        ShareInstagramIntegrationRequest request,
        CancellationToken cancellationToken = default);

    Task<Result> UnshareAsync(
        Guid integrationId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<Result> DisconnectAsync(Guid integrationId, CancellationToken cancellationToken = default);

    Task<Result<InstagramPublishingCredentials>> GetPublishingCredentialsAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}

/// <summary>Decrypted credentials used only inside the server-side Instagram adapter.</summary>
public sealed record InstagramPublishingCredentials(string InstagramAccountId, string AccessToken);

/// <summary>Decrypted per-user Instagram credentials for a later publishing adapter.</summary>
public sealed record InstagramActiveConnection(string InstagramAccountId, string AccessToken);
