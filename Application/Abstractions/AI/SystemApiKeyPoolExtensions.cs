namespace APCS.Application.Abstractions.AI;

/// <summary>Making images on the platform's keys, the same way for every feature that makes them.</summary>
public static class SystemApiKeyPoolExtensions
{
    /// <summary>
    /// Makes one image on the platform's keys in turn. Every request made on a platform key counts toward its daily
    /// limit, except one the provider turned the account away for (<see cref="ImageGenerationResult.StopsJob"/>): that
    /// key is passed over for the rest of the day and the image is asked of the next one. Once every platform key is used
    /// up, the Seller's own key (<paramref name="ownKey"/>) takes over when they have one; without one the result is an
    /// account refusal saying the platform has made as many images as it allows today.
    /// A key that still has too many images at once after the provider's own waits (<see cref="ImageGenerationResult.KeyBusy"/>)
    /// gets its use back and stays in use, and the image is asked of another key. When no other key can take it, the
    /// image fails as busy: the Seller's own key is not charged for the platform's keys being busy.
    /// </summary>
    public static async Task<ImageGenerationResult> GenerateImageAsync(this ISystemApiKeyPool pool, string provider, string? ownKey,
        Func<string, Task<ImageGenerationResult>> generate, CancellationToken cancellationToken = default, bool allowOwnKey = true)
    {
        var busyKeys = new HashSet<string>();
        ImageGenerationResult? busy = null;
        while (true)
        {
            await using var lease = await pool.AcquireAsync(provider, busyKeys, cancellationToken);
            if (lease is null)
            {
                if (busy is not null) return busy;
                if (allowOwnKey && ownKey is not null) return await generate(ownKey);
                if (!pool.HasKeys(provider))
                    return ImageGenerationResult.AccountRefused(
                        $"The platform's {ImageGenerationProviders.Label(provider)} service is unavailable. Contact support."
                        + (allowOwnKey ? " You can also use your own key; connect one in API Keys if needed." : ""), provider);
                var refused = await pool.HasRefusedKeyTodayAsync(provider, cancellationToken);
                return ImageGenerationResult.AccountRefused(UnavailableMessage(provider, refused, allowOwnKey), provider);
            }

            var result = await generate(lease.ApiKey);
            if (result.KeyBusy)
            {
                await lease.RefundAsync(CancellationToken.None);
                busyKeys.Add(lease.KeyId);
                busy = result;
                continue;
            }
            if (!result.StopsJob) return result;
            await lease.DisableForTodayAsync(result.ErrorMessage ?? "The provider refused the account.", CancellationToken.None);
        }
    }

    /// <summary>What a Seller is told when the platform's keys for the provider are used up for today.</summary>
    public static string UsedUpMessage(string provider) => UnavailableMessage(provider, false, true);

    /// <summary>Explains unavailable platform keys without exposing provider account details.</summary>
    public static string UnavailableMessage(string provider, bool refused, bool allowOwnKey)
    {
        var name = ImageGenerationProviders.Label(provider);
        var reason = refused
            ? $"The platform's {name} keys are unavailable. The provider refused at least one account; other keys may have reached their daily limit. Contact support to check billing and account access."
            : $"The platform's {name} keys have reached their daily limit. Try again tomorrow (UTC).";
        return allowOwnKey ? reason + " You can also use your own key; connect one in API Keys if needed." : reason;
    }
}
