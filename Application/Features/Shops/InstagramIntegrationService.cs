using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Caching;
using APCS.Application.Abstractions.Instagram;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Common.Validation;
using APCS.Application.Features.Shops.Dtos.Request;
using APCS.Application.Features.Shops.Dtos.Response;
using APCS.Common.Models;
using APCS.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace APCS.Application.Features.Shops;

/// <inheritdoc />
public sealed class InstagramIntegrationService(
    ICurrentUser currentUser,
    ICacheService cache,
    IRepository<InstagramIntegration> integrations,
    IRepository<InstagramIntegrationUser> integrationUsers,
    IRepository<User> users,
    IUnitOfWork unitOfWork,
    IApiKeyCredentials credentials,
    IInstagramAccountClient accounts,
    IInstagramOAuthClient oauth,
    IValidator<ConnectInstagramRequest> connectValidator,
    IValidator<ShareInstagramIntegrationRequest> shareValidator,
    IOptions<InstagramOAuthSettings> options,
    TimeProvider timeProvider,
    ILogger<InstagramIntegrationService> logger) : IInstagramIntegrationService
{
    internal static readonly TimeSpan OAuthStateLifetime = TimeSpan.FromMinutes(10);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> StateLocks = new(StringComparer.Ordinal);
    private readonly InstagramOAuthSettings instagram = options.Value;

    internal static string StateKey(string state) => $"instagram:oauth:state:{state}";
    internal static string SelectionKey(string selectionId) => $"instagram:oauth:selection:{selectionId}";

    public async Task<Result<string>> GetConnectUrlAsync(CancellationToken cancellationToken = default)
    {
        var started = await StartOAuthAsync(cancellationToken);
        return started.IsSuccess
            ? Result.Success(started.Value.AuthorizationUrl)
            : Result.Failure<string>(started.Error);
    }

    public async Task<Result<StartInstagramConnectionResponse>> StartOAuthAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<StartInstagramConnectionResponse>(Unauthenticated());
        if (!oauth.IsConfigured)
            return Result.Failure<StartInstagramConnectionResponse>(Error.Failure(
                "instagram.oauth_not_configured",
                "Instagram OAuth is not configured on this server."));

        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        await cache.SetAsync(
            StateKey(state),
            new PendingInstagramConnection(state, userId, timeProvider.GetUtcNow().UtcDateTime),
            OAuthStateLifetime,
            cancellationToken);
        return Result.Success(new StartInstagramConnectionResponse(oauth.BuildAuthorizationUrl(state)));
    }

    public async Task<CompleteInstagramConnectionResponse> CompleteOAuthAsync(
        string? code,
        string? state,
        string? error,
        CancellationToken cancellationToken = default)
    {
        var pending = await ConsumeStateAsync(state, cancellationToken);
        if (!string.IsNullOrWhiteSpace(error))
        {
            logger.LogWarning("Instagram OAuth was denied with error code {ErrorCode}", error);
            return Return(pending is null ? "expired" : "denied");
        }

        if (pending is null || string.IsNullOrWhiteSpace(code))
            return Return("expired");

        var token = await oauth.ExchangeCodeAsync(code, cancellationToken);
        if (token.IsFailure)
            return Return(token.Error.Code == "instagram.needs_reconnect" ? "reconnect" : "failed");

        var granted = await oauth.GetGrantedPermissionsAsync(token.Value.AccessToken, cancellationToken);
        if (granted.IsFailure)
            return Return(granted.Error.Code == "instagram.needs_reconnect" ? "reconnect" : "failed");

        var required = RequiredPermissions();
        var missing = required
            .Where(permission => !granted.Value.Contains(permission, StringComparer.OrdinalIgnoreCase))
            .ToArray();
        if (missing.Length > 0)
            return Return("missing_permissions", detail: string.Join(',', missing));

        var available = await oauth.GetInstagramAccountsAsync(token.Value.AccessToken, cancellationToken);
        if (available.IsFailure)
            return Return(available.Error.Code == "instagram.needs_reconnect" ? "reconnect" : "failed");
        if (available.Value.Count == 0)
            return Return("no_instagram_account", detail: "professional_account_required");

        if (available.Value.Count == 1)
        {
            var saved = await SaveConnectionAsync(
                pending.UserId,
                token.Value.AccessToken,
                available.Value[0],
                granted.Value,
                token.Value.ExpiresAtUtc,
                isDefault: true,
                cancellationToken);
            return saved.IsSuccess ? Return("connected") : Return("failed");
        }

        var selectionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        await cache.SetAsync(
            SelectionKey(selectionId),
            new PendingInstagramSelection(
                selectionId,
                pending.UserId,
                credentials.Protect(token.Value.AccessToken),
                token.Value.ExpiresAtUtc,
                string.Join(',', granted.Value.Order(StringComparer.OrdinalIgnoreCase)),
                available.Value),
            OAuthStateLifetime,
            cancellationToken);
        return new CompleteInstagramConnectionResponse(
            oauth.BuildReturnUrl("select", selectionId),
            "select");
    }

    public async Task<Result<InstagramPendingSelectionResponse>> GetPendingSelectionAsync(
        string selectionId,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<InstagramPendingSelectionResponse>(Unauthenticated());
        var selection = await cache.GetAsync<PendingInstagramSelection>(SelectionKey(selectionId), cancellationToken);
        if (selection is null || selection.UserId != userId)
            return Result.Failure<InstagramPendingSelectionResponse>(Error.NotFound(
                "instagram.selection_expired",
                "The Instagram account selection has expired. Please start the connection again."));

        return Result.Success(new InstagramPendingSelectionResponse(
            selection.SelectionId,
            selection.Accounts.Select(account => new InstagramAccountChoice(
                account.PageId,
                account.PageName,
                account.InstagramAccountId,
                account.InstagramUsername)).ToArray()));
    }

    public async Task<Result<InstagramIntegrationResponse>> SelectPendingAccountAsync(
        string selectionId,
        SelectInstagramAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<InstagramIntegrationResponse>(Unauthenticated());
        if (string.IsNullOrWhiteSpace(request.InstagramAccountId))
            return Result.Failure<InstagramIntegrationResponse>(Error.Validation("Instagram account ID is required."));

        var key = SelectionKey(selectionId);
        var gate = StateLocks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var selection = await cache.GetAsync<PendingInstagramSelection>(key, cancellationToken);
            if (selection is null || selection.UserId != userId)
                return Result.Failure<InstagramIntegrationResponse>(Error.NotFound(
                    "instagram.selection_expired",
                    "The Instagram account selection has expired. Please start the connection again."));

            await cache.RemoveAsync(key, cancellationToken);
            var account = selection.Accounts.SingleOrDefault(item =>
                string.Equals(item.InstagramAccountId, request.InstagramAccountId.Trim(), StringComparison.Ordinal));
            if (account is null)
                return Result.Failure<InstagramIntegrationResponse>(Error.Validation("The selected Instagram account is not available."));

            return await SaveConnectionAsync(
                userId,
                credentials.Unprotect(selection.AccessTokenEncrypted),
                account,
                selection.GrantedPermissions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase),
                selection.ExpiresAtUtc,
                isDefault: true,
                cancellationToken);
        }
        finally
        {
            gate.Release();
            StateLocks.TryRemove(key, out _);
        }
    }

    public async Task<Result<IReadOnlyList<InstagramIntegrationResponse>>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<IReadOnlyList<InstagramIntegrationResponse>>(Unauthenticated());

        var rows = await integrations.Query()
            .Where(row => row.DeletedAt == null && row.IsActive
                && (row.OwnerUserId == userId || row.Users.Any(member => member.UserId == userId)))
            .OrderByDescending(row => row.IsDefault)
            .ThenBy(row => row.InstagramUsername)
            .ToListAsync(cancellationToken);
        var memberships = await integrationUsers.Query()
            .Where(row => row.UserId == userId && rows.Select(integration => integration.Id).Contains(row.InstagramIntegrationId))
            .ToDictionaryAsync(row => row.InstagramIntegrationId, cancellationToken);

        return Result.Success<IReadOnlyList<InstagramIntegrationResponse>>(rows.Select(row =>
            new InstagramIntegrationResponse(
                row.Id,
                row.InstagramAccountId,
                row.InstagramUsername,
                row.IsDefault,
                row.OwnerUserId == userId,
                row.OwnerUserId == userId ? "manager" : memberships.GetValueOrDefault(row.Id)?.Role ?? "publisher",
                row.UpdatedAt,
                row.Status,
                row.PageId)).ToArray());
    }

    public async Task<Result<InstagramIntegrationResponse>> ConnectAsync(
        ConnectInstagramRequest request,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid userId)
            return Result.Failure<InstagramIntegrationResponse>(Unauthenticated());
        var validation = await connectValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure<InstagramIntegrationResponse>(validation.ToValidationError());
        var account = await accounts.ResolveAsync(request.AccessToken.Trim(), request.InstagramAccountId?.Trim(), cancellationToken);
        if (account.IsFailure)
            return Result.Failure<InstagramIntegrationResponse>(account.Error);

        return await SaveConnectionAsync(
            userId,
            request.AccessToken.Trim(),
            new InstagramPageAccount(string.Empty, string.Empty, account.Value.Id, account.Value.Username),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            expiresAtUtc: null,
            request.IsDefault,
            cancellationToken);
    }

    private async Task<Result<InstagramIntegrationResponse>> SaveConnectionAsync(
        Guid userId,
        string accessToken,
        InstagramPageAccount account,
        IReadOnlySet<string> grantedPermissions,
        DateTime? expiresAtUtc,
        bool isDefault,
        CancellationToken cancellationToken)
    {
        var existing = (await integrations.FindAsync(row => row.OwnerUserId == userId
                && row.InstagramAccountId == account.InstagramAccountId
                && row.DeletedAt == null,
            cancellationToken)).SingleOrDefault();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var existingId = existing?.Id ?? Guid.Empty;
        var added = existing is null;
        if (isDefault)
        {
            var defaults = await integrations.FindAsync(row => row.OwnerUserId == userId
                && row.Id != existingId
                && row.DeletedAt == null
                && row.IsDefault,
                cancellationToken);
            foreach (var row in defaults)
            {
                row.IsDefault = false;
                row.UpdatedAt = now;
                await integrations.UpdateAsync(row, cancellationToken: cancellationToken);
            }
        }

        existing ??= new InstagramIntegration
        {
            Id = Guid.NewGuid(),
            OwnerUserId = userId,
            CreatedAt = now,
        };
        existing.InstagramAccountId = account.InstagramAccountId;
        existing.InstagramUsername = account.InstagramUsername;
        existing.PageId = string.IsNullOrWhiteSpace(account.PageId) ? null : account.PageId;
        existing.GrantedPermissions = string.Join(',', grantedPermissions.Order(StringComparer.OrdinalIgnoreCase));
        existing.Status = "Active";
        existing.AccessTokenEncrypted = credentials.Protect(accessToken);
        existing.AccessTokenLast4 = accessToken[^4..];
        existing.AccessTokenExpiresAt = expiresAtUtc;
        existing.IsDefault = isDefault || existing.IsDefault;
        existing.IsActive = true;
        existing.LastCheckedAt = now;
        existing.LastCheckSucceeded = true;
        existing.DeletedAt = null;
        existing.UpdatedAt = now;

        if (added)
            await integrations.AddAsync(existing, cancellationToken: cancellationToken);
        else
            await integrations.UpdateAsync(existing, cancellationToken: cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(Map(existing, userId, "manager"));
    }

    public async Task<Result> ShareAsync(Guid integrationId, ShareInstagramIntegrationRequest request, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid ownerId)
            return Result.Failure(Unauthenticated());
        var validation = await shareValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
            return Result.Failure(validation.ToValidationError());
        var integration = await integrations.GetByIdAsync(integrationId, cancellationToken);
        if (integration is null || integration.DeletedAt is not null || !integration.IsActive)
            return Result.Failure(NotFound());
        if (integration.OwnerUserId != ownerId)
            return Result.Failure(Forbidden());
        if (request.UserId == ownerId)
            return Result.Failure(Error.Validation("The owner already has manager access."));
        if (await users.GetByIdAsync(request.UserId, cancellationToken) is not { DeletedAt: null } target)
            return Result.Failure(Error.NotFound("instagram.user_not_found", "The user to share with was not found."));
        if (!string.Equals(target.AccountStatus, "active", StringComparison.OrdinalIgnoreCase))
            return Result.Failure(Error.Conflict("instagram.user_inactive", "The user to share with is not active."));

        var member = (await integrationUsers.FindAsync(row => row.InstagramIntegrationId == integrationId
            && row.UserId == request.UserId, cancellationToken)).SingleOrDefault();
        var added = member is null;
        member ??= new InstagramIntegrationUser
        {
            InstagramIntegrationId = integrationId,
            UserId = request.UserId,
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime,
        };
        member.Role = request.Role.Trim().ToLowerInvariant();
        if (added)
            await integrationUsers.AddAsync(member, cancellationToken: cancellationToken);
        else
            await integrationUsers.UpdateAsync(member, cancellationToken: cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> UnshareAsync(Guid integrationId, Guid userId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid ownerId)
            return Result.Failure(Unauthenticated());
        var integration = await integrations.GetByIdAsync(integrationId, cancellationToken);
        if (integration is null || integration.DeletedAt is not null)
            return Result.Failure(NotFound());
        if (integration.OwnerUserId != ownerId)
            return Result.Failure(Forbidden());
        var member = (await integrationUsers.FindAsync(row => row.InstagramIntegrationId == integrationId && row.UserId == userId,
            cancellationToken)).SingleOrDefault();
        if (member is null)
            return Result.Failure(Error.NotFound("instagram.share_not_found", "The user does not have access to this Instagram connection."));
        await integrationUsers.RemoveAsync(member, saveChange: true, cancellationToken);
        return Result.Success();
    }

    public async Task<Result> DisconnectAsync(Guid integrationId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not Guid ownerId)
            return Result.Failure(Unauthenticated());
        var integration = await integrations.GetByIdAsync(integrationId, cancellationToken);
        if (integration is null || integration.DeletedAt is not null)
            return Result.Failure(NotFound());
        if (integration.OwnerUserId != ownerId)
            return Result.Failure(Forbidden());
        integration.IsActive = false;
        integration.IsDefault = false;
        integration.Status = "NeedsReconnect";
        integration.DeletedAt = timeProvider.GetUtcNow().UtcDateTime;
        integration.AccessTokenEncrypted = string.Empty;
        integration.AccessTokenLast4 = null;
        integration.AccessTokenExpiresAt = null;
        integration.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await integrations.UpdateAsync(integration, saveChange: true, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<InstagramActiveConnection>> GetActiveConnectionAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var integration = await integrations.Query()
            .Where(row => row.OwnerUserId == userId && row.DeletedAt == null && row.IsActive && row.Status == "Active")
            .OrderByDescending(row => row.IsDefault)
            .ThenByDescending(row => row.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (integration is null)
            return Result.Failure<InstagramActiveConnection>(Error.Conflict("instagram.not_configured", "Connect an Instagram account before publishing."));
        if (integration.AccessTokenExpiresAt is { } expiresAt && expiresAt <= timeProvider.GetUtcNow().UtcDateTime)
        {
            integration.Status = "NeedsReconnect";
            await integrations.UpdateAsync(integration, saveChange: true, cancellationToken);
            return Result.Failure<InstagramActiveConnection>(Error.Conflict("instagram.needs_reconnect", "The Instagram connection has expired. Connect it again."));
        }
        try
        {
            return Result.Success(new InstagramActiveConnection(
                integration.InstagramAccountId,
                credentials.Unprotect(integration.AccessTokenEncrypted)));
        }
        catch (CryptographicException)
        {
            return Result.Failure<InstagramActiveConnection>(Error.Conflict("instagram.needs_reconnect", "The Instagram connection cannot be read on this server. Connect it again."));
        }
    }

    public async Task<Result> MarkNeedsReconnectAsync(
        Guid userId,
        string instagramAccountId,
        CancellationToken cancellationToken = default)
    {
        var integration = await integrations.Query()
            .Where(row => row.InstagramAccountId == instagramAccountId
                && row.DeletedAt == null
                && row.IsActive
                && (row.OwnerUserId == userId || row.Users.Any(member => member.UserId == userId)))
            .FirstOrDefaultAsync(cancellationToken);
        if (integration is null)
            return Result.Failure(Error.Conflict("instagram.not_configured", "The Instagram connection was not found."));

        integration.Status = "NeedsReconnect";
        integration.LastCheckedAt = timeProvider.GetUtcNow().UtcDateTime;
        integration.LastCheckSucceeded = false;
        integration.UpdatedAt = timeProvider.GetUtcNow().UtcDateTime;
        await integrations.UpdateAsync(integration, saveChange: true, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<InstagramPublishingCredentials>> GetPublishingCredentialsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var integration = await integrations.Query()
            .Where(row => row.DeletedAt == null && row.IsActive && row.Status == "Active"
                && (row.OwnerUserId == userId || row.Users.Any(member => member.UserId == userId)))
            .OrderByDescending(row => row.IsDefault)
            .ThenByDescending(row => row.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (integration is null)
            return Result.Failure<InstagramPublishingCredentials>(Error.Conflict("instagram.not_configured", "Connect an Instagram account before publishing."));
        if (integration.AccessTokenExpiresAt is { } expiresAt && expiresAt <= timeProvider.GetUtcNow().UtcDateTime)
            return Result.Failure<InstagramPublishingCredentials>(Error.Conflict("instagram.needs_reconnect", "The Instagram connection has expired. Connect it again."));
        try
        {
            return Result.Success(new InstagramPublishingCredentials(integration.InstagramAccountId, credentials.Unprotect(integration.AccessTokenEncrypted)));
        }
        catch (CryptographicException)
        {
            return Result.Failure<InstagramPublishingCredentials>(Error.Conflict("instagram.needs_reconnect", "The Instagram connection cannot be read on this server. Connect it again."));
        }
    }

    private async Task<PendingInstagramConnection?> ConsumeStateAsync(string? state, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(state))
            return null;
        var key = StateKey(state);
        var gate = StateLocks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            var pending = await cache.GetAsync<PendingInstagramConnection>(key, cancellationToken);
            await cache.RemoveAsync(key, cancellationToken);
            if (pending is null)
                return null;
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(pending.State),
                Encoding.UTF8.GetBytes(state)) ? pending : null;
        }
        finally
        {
            gate.Release();
            StateLocks.TryRemove(key, out _);
        }
    }

    private string[] RequiredPermissions() => instagram.RequiredPermissions
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static InstagramIntegrationResponse Map(InstagramIntegration row, Guid userId, string? role = null) =>
        new(row.Id, row.InstagramAccountId, row.InstagramUsername, row.IsDefault,
            row.OwnerUserId == userId, row.OwnerUserId == userId ? "manager" : role ?? "publisher", row.UpdatedAt,
            row.Status, row.PageId);

    private CompleteInstagramConnectionResponse Return(string outcome, string? selectionId = null, string? detail = null) =>
        new(oauth.BuildReturnUrl(outcome, selectionId, detail), outcome);

    private static Error Unauthenticated() => Error.Unauthorized("instagram.unauthenticated", "Please sign in first.");
    private static Error Forbidden() => Error.Forbidden("instagram.forbidden", "Only the Instagram connection owner can manage sharing.");
    private static Error NotFound() => Error.NotFound("instagram.not_found", "The Instagram connection no longer exists.");

    public sealed record PendingInstagramConnection(string State, Guid UserId, DateTime CreatedAtUtc);

    public sealed record PendingInstagramSelection(
        string SelectionId,
        Guid UserId,
        string AccessTokenEncrypted,
        DateTime? ExpiresAtUtc,
        string GrantedPermissions,
        IReadOnlyList<InstagramPageAccount> Accounts);
}
