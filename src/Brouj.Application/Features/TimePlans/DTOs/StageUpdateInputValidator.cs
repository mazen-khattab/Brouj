using Brouj.Application.Features.TimePlans.Services;
using FluentValidation;

namespace Brouj.Application.Features.TimePlans.DTOs;

public sealed class StageUpdateInputValidator : AbstractValidator<StageUpdateInput>
{
    public StageUpdateInputValidator()
    {
        Include(new TimePlanInputValidator());
        RuleFor(input => input.Status).IsInEnum();
        RuleFor(input => input).Custom((input, context) =>
            StagePricingRules.Validate(input.Price, input.PricingDate, context.AddFailure));
    }
}
