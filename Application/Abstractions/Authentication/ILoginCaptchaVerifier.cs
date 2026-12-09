namespace APCS.Application.Abstractions.Authentication;

public interface ILoginCaptchaVerifier
{
    string? SiteKey { get; }
    Task<LoginCaptchaResult> VerifyAsync(string token, CancellationToken cancellationToken);
}

public enum LoginCaptchaResult
{
    Unavailable,
    Invalid,
    Valid
}
