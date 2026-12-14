using APCS.Application.Features.Auth.Common;

namespace APCS.Application.Features.Auth.Dtos.Request;

public sealed record RefreshLoginCaptchaRequestDto(string Email, RequestContext? Context = null);
