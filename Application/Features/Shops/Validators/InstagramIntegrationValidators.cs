using APCS.Application.Features.Shops.Dtos.Request;
using FluentValidation;

namespace APCS.Application.Features.Shops.Validators;

public sealed class ConnectInstagramRequestValidator : AbstractValidator<ConnectInstagramRequest>
{
    public ConnectInstagramRequestValidator()
    {
        RuleFor(request => request.AccessToken)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(4000);
        RuleFor(request => request.InstagramAccountId)
            .MaximumLength(255)
            .When(request => request.InstagramAccountId is not null);
    }
}

public sealed class ShareInstagramIntegrationRequestValidator : AbstractValidator<ShareInstagramIntegrationRequest>
{
    public ShareInstagramIntegrationRequestValidator()
    {
        RuleFor(request => request.UserId).NotEmpty();
        RuleFor(request => request.Role)
            .Must(role => string.Equals(role, "publisher", StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, "manager", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Role must be publisher or manager.");
    }
}
