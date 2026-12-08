using System.Security.Cryptography;
using System.Text;
using APCS.Application.Abstractions.Authentication;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;
using SkiaSharp;
using StackExchange.Redis;

namespace APCS.Infrastructure.Services;

public sealed class RedisLoginCaptchaService(
    IConnectionMultiplexer redis,
    IOptions<RedisOptions> options) : ILoginCaptchaService
{
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const int CodeLength = 6;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private static readonly Lazy<SKTypeface> CaptchaTypeface = new(() =>
        SKTypeface.FromFamilyName("monospace", SKFontStyle.Bold));

    public async Task<LoginCaptchaChallenge> CreateAsync(string email, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = Guid.NewGuid();
        var answer = RandomNumberGenerator.GetString(Alphabet, CodeLength);
        var image = RenderImage(answer);
        await redis.GetDatabase()
            .StringSetAsync(Key(email, id), Digest(id, answer), Lifetime, keepTtl: false)
            .WaitAsync(cancellationToken);
        return new LoginCaptchaChallenge(id, Convert.ToBase64String(image));
    }

    public async Task<bool> VerifyAsync(
        string email, Guid challengeId, string answer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stored = await redis.GetDatabase().StringGetDeleteAsync(Key(email, challengeId)).WaitAsync(cancellationToken);
        return (byte[]?)stored is { } expected &&
            CryptographicOperations.FixedTimeEquals(expected, Digest(challengeId, answer));
    }

    private RedisKey Key(string email, Guid id)
    {
        var subject = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email)));
        return $"{options.Value.InstanceName}auth:login-captcha:{subject}:{id:N}";
    }

    private static byte[] Digest(Guid id, string answer) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{id:N}:{answer.Trim().ToUpperInvariant()}"));

    private static byte[] RenderImage(string answer)
    {
        const int width = 226;
        const int height = 72;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xF4, 0xF6, 0xFA));
        using var lines = new SKPaint { Color = new SKColor(0xC1, 0xC9, 0xD7), IsAntialias = true, StrokeWidth = 1.3f };
        for (var line = 0; line < 4; line++)
        {
            canvas.DrawLine(0, RandomNumberGenerator.GetInt32(height), width, RandomNumberGenerator.GetInt32(height), lines);
        }

        using var font = new SKFont(CaptchaTypeface.Value, 34);
        using var text = new SKPaint { Color = new SKColor(0x22, 0x33, 0x4E), IsAntialias = true };
        for (var index = 0; index < answer.Length; index++)
        {
            canvas.DrawText(answer[index].ToString(), 16 + index * 34,
                RandomNumberGenerator.GetInt32(42, 56), SKTextAlign.Left, font, text);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
