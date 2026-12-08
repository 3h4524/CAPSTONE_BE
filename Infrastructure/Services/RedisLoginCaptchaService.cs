using System.Security.Cryptography;
using System.Text;
using APCS.Application.Abstractions.Authentication;
using APCS.Infrastructure.Options;
using Microsoft.Extensions.Options;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using StackExchange.Redis;

namespace APCS.Infrastructure.Services;

public sealed class RedisLoginCaptchaService(
    IConnectionMultiplexer redis,
    IOptions<RedisOptions> options) : ILoginCaptchaService
{
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const int CodeLength = 6;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private static readonly Lazy<Font> CaptchaFont = new(CreateFont);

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
        using var image = new Image<Rgba32>(width, height, Color.ParseHex("#F4F6FA"));
        image.Mutate(context =>
        {
            for (var line = 0; line < 4; line++)
            {
                context.DrawLine(Color.ParseHex("#C1C9D7"), 1.3f,
                    new PointF(0, RandomNumberGenerator.GetInt32(height)),
                    new PointF(width, RandomNumberGenerator.GetInt32(height)));
            }

            for (var index = 0; index < answer.Length; index++)
            {
                var position = new PointF(16 + index * 34, RandomNumberGenerator.GetInt32(10, 24));
                context.DrawText(answer[index].ToString(), CaptchaFont.Value, Color.ParseHex("#22334E"), position);
            }
        });

        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static Font CreateFont()
    {
        string[] families = ["DejaVu Sans Mono", "Consolas", "Menlo"];
        foreach (var family in families)
        {
            if (SystemFonts.TryGet(family, out var match))
            {
                return match.CreateFont(34, FontStyle.Bold);
            }
        }

        throw new InvalidOperationException("A system monospace font is required to render the login CAPTCHA.");
    }
}
