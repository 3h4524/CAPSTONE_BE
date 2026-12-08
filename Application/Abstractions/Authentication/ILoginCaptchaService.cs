namespace APCS.Application.Abstractions.Authentication;

public interface ILoginCaptchaService
{
    Task<LoginCaptchaChallenge> CreateAsync(string email, CancellationToken cancellationToken);
    Task<bool> VerifyAsync(string email, Guid challengeId, string answer, CancellationToken cancellationToken);
}

public sealed record LoginCaptchaChallenge(Guid Id, string Image);
