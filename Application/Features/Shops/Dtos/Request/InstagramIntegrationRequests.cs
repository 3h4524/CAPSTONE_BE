namespace APCS.Application.Features.Shops.Dtos.Request;

/// <summary>Connects an Instagram account to the current seller.</summary>
public sealed record ConnectInstagramRequest(
    string AccessToken,
    string? InstagramAccountId = null,
    bool IsDefault = true);

/// <summary>Grants another active user permission to publish through an Instagram connection.</summary>
public sealed record ShareInstagramIntegrationRequest(
    Guid UserId,
    string Role = "publisher");

/// <summary>Selects one Instagram account after Meta returned multiple Page accounts.</summary>
public sealed record SelectInstagramAccountRequest(string InstagramAccountId);
