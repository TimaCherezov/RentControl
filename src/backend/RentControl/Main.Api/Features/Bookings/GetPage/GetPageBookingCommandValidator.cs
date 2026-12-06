using FluentValidation;
using Main.Api.Features.Validation;

namespace Main.Api.Features.Bookings.GetPage;

public class GetPageBookingCommandValidator : AbstractValidator<GetPageBookingCommand>
{
    public GetPageBookingCommandValidator()
    {
        RuleFor(x => x.Status).OptionalIsInEnum();
        RuleFor(x => x.PageNumber).GreaterThan(0);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.UserId).Id();
    }
}
