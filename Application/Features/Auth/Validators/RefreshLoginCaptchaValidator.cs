using APCS.Application.Features.Auth.Dtos.Request;
using FluentValidation;

namespace APCS.Application.Features.Auth.Validators;

public sealed class RefreshLoginCaptchaValidator : AbstractValidator<RefreshLoginCaptchaRequestDto>
{
    public RefreshLoginCaptchaValidator()
    {
        RuleFor(request => request.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(254);
    }
}
