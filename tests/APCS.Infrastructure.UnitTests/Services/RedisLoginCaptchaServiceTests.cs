using System.Security.Cryptography;
using System.Text;
using APCS.Infrastructure.Options;
using APCS.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using StackExchange.Redis;

namespace APCS.Infrastructure.UnitTests.Services;

[TestClass]
public sealed class RedisLoginCaptchaServiceTests
{
    private const string Email = "seller@example.com";
    private static readonly Guid ChallengeId = Guid.Parse("68f73fe0-92d3-4ede-b80c-14e0d47b37a9");

    [TestMethod]
    public async Task CreateAsync_RendersPngAndStoresDigestWithTwoMinuteLifetime()
    {
        var database = new Mock<IDatabase>();
        database.Setup(candidate => candidate.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(),
            TimeSpan.FromMinutes(2), false, When.Always, CommandFlags.None)).ReturnsAsync(true);

        var challenge = await CreateService(database).CreateAsync(Email, CancellationToken.None);

        challenge.Id.Should().NotBeEmpty();
        using var image = Image.Load<Rgba32>(Convert.FromBase64String(challenge.Image));
        image.Width.Should().Be(226);
        image.Height.Should().Be(72);
        var pixels = new Rgba32[image.Width * image.Height];
        image.CopyPixelDataTo(pixels);
        pixels.Should().Contain(pixel => pixel.B < 100);
        database.Verify(candidate => candidate.StringSetAsync(Key(Email, challenge.Id),
            It.Is<RedisValue>(value => ((byte[]?)value)!.Length == 32),
            TimeSpan.FromMinutes(2), false, When.Always, CommandFlags.None), Times.Once);
    }

    [TestMethod]
    [DataRow("abc234", true)]
    [DataRow("BAD234", false)]
    public async Task VerifyAsync_ConsumesChallengeOnTheFirstSubmission(string answer, bool accepted)
    {
        var database = new Mock<IDatabase>();
        database.SetupSequence(candidate => candidate.StringGetDeleteAsync(Key(Email, ChallengeId), CommandFlags.None))
            .ReturnsAsync((RedisValue)SHA256.HashData(Encoding.UTF8.GetBytes($"{ChallengeId:N}:ABC234")))
            .ReturnsAsync(RedisValue.Null);
        var service = CreateService(database);

        var first = await service.VerifyAsync(Email, ChallengeId, answer, CancellationToken.None);
        var retry = await service.VerifyAsync(Email, ChallengeId, "ABC234", CancellationToken.None);

        first.Should().Be(accepted);
        retry.Should().BeFalse();
    }

    [TestMethod]
    public async Task VerifyAsync_RejectsChallengeUnderAnotherEmail()
    {
        var database = new Mock<IDatabase>();
        database.Setup(candidate => candidate.StringGetDeleteAsync(Key("other@example.com", ChallengeId), CommandFlags.None))
            .ReturnsAsync(RedisValue.Null);
        var service = CreateService(database);

        var result = await service.VerifyAsync("other@example.com", ChallengeId, "ABC234", CancellationToken.None);

        result.Should().BeFalse();
        database.Verify(candidate => candidate.StringGetDeleteAsync(Key(Email, ChallengeId), CommandFlags.None), Times.Never);
    }

    private static RedisLoginCaptchaService CreateService(Mock<IDatabase> database)
    {
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(candidate => candidate.GetDatabase(-1, null)).Returns(database.Object);
        return new RedisLoginCaptchaService(redis.Object,
            Microsoft.Extensions.Options.Options.Create(new RedisOptions { InstanceName = "test:" }));
    }

    private static RedisKey Key(string email, Guid id)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(email)));
        return $"test:auth:login-captcha:{hash}:{id:N}";
    }
}
