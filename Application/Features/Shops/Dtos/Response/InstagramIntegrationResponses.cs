namespace APCS.Application.Features.Shops.Dtos.Response;

/// <summary>Instagram connection metadata. The access token is never returned.</summary>
public sealed record InstagramIntegrationResponse(
    Guid Id,
    string InstagramAccountId,
    string? InstagramUsername,
    bool IsDefault,
    bool IsOwner,
    string Role,
    DateTime UpdatedAt,
    string Status = "Active",
    string? PageId = null);

/// <summary>The authorization URL the browser opens for Instagram Business Login.</summary>
public sealed record StartInstagramConnectionResponse(string AuthorizationUrl);

/// <summary>The callback result that redirects the browser back to the FE.</summary>
public sealed record CompleteInstagramConnectionResponse(string RedirectUrl, string Outcome);

/// <summary>One account the current user may select after OAuth returns multiple accounts.</summary>
public sealed record InstagramAccountChoice(
    string PageId,
    string PageName,
    string InstagramAccountId,
    string? InstagramUsername);

/// <summary>Pending OAuth selection metadata. It never contains a token.</summary>
public sealed record InstagramPendingSelectionResponse(
    string SelectionId,
    IReadOnlyList<InstagramAccountChoice> Accounts);
