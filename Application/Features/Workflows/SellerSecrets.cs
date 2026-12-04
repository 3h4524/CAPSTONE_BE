using System.Security.Cryptography;
using APCS.Application.Abstractions.Authentication;
using APCS.Application.Abstractions.Commerce;
using APCS.Application.Abstractions.Persistence;
using APCS.Application.Features.Shops;
using APCS.Domain.Entities;

namespace APCS.Application.Features.Workflows;

/// <summary>
/// Whether this server can read the secrets a seller saved for publishing. They are encrypted with the key ring of the
/// server that saved them, and several servers may share one database: another one finds the seller's steps but cannot
/// read their keys.
/// </summary>
public interface ISellerSecrets
{
    /// <summary>
    /// What the seller saved that this server cannot read ("Printify API key", "Etsy connection"), or null when it can read
    /// everything asked for (or the seller saved none of it).
    /// </summary>
    Task<string?> UnreadableAsync(Guid userId, bool printifyKey, bool etsyShop, CancellationToken cancellationToken);
}

/// <summary>Reads the same Printify key and Etsy shop that publishing uses, and only tells whether they decrypt here.</summary>
public sealed class SellerSecrets(IApiKeyRepository keys, IApiKeyCredentials credentials, IRepository<EtsyIntegration> integrations,
    IEtsyShopClient etsy) : ISellerSecrets
{
    internal const string PrintifyKey = "Printify API key";
    internal const string EtsyShop = "Etsy connection";

    public async Task<string?> UnreadableAsync(Guid userId, bool printifyKey, bool etsyShop, CancellationToken cancellationToken)
    {
        if (printifyKey)
        {
            var key = (await keys.ListOwnedAsync(userId, cancellationToken))
                .Where(row => string.Equals(row.ServiceProvider.Trim(), PrintifyService.KeyProvider, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(row => row.CreatedAt)
                .FirstOrDefault();
            if (key is not null && !Readable(key.KeyValueEncrypted, credentials.Unprotect))
                return PrintifyKey;
        }
        if (etsyShop)
        {
            var shop = (await integrations.FindAsync(row => row.UserId == userId && row.DeletedAt == null && row.IsActive != false, cancellationToken))
                .OrderByDescending(row => row.IsDefault == true).ThenByDescending(row => row.UpdatedAt)
                .FirstOrDefault();
            // The refresh token renews the access token, so it is the one that must be readable.
            if (shop is not null && !Readable(shop.EtsyRefreshTokenEncrypted ?? shop.EtsyOauthTokenEncrypted, etsy.Unprotect))
                return EtsyShop;
        }
        return null;
    }

    private static bool Readable(string? encrypted, Func<string, string> unprotect)
    {
        if (string.IsNullOrEmpty(encrypted))
            return true;
        try
        {
            unprotect(encrypted);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
