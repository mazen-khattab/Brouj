using FluentValidation;
using Brouj.Application.Features.TimePlans.Services;

namespace Brouj.Application.Features.TimePlans.DTOs;

public sealed class StageDraftInputValidator : AbstractValidator<StageDraftInput>
{
    public StageDraftInputValidator()
    {
        Include(new TemplateStageDraftInputValidator());

        RuleFor(input => input.Status).IsInEnum();
        RuleFor(input => input).Custom((input, context) =>
        {
            if (input.StageTemplateId.HasValue)
            {
                if (input.Price.HasValue || input.PricingDate.HasValue)
                    context.AddFailure(nameof(input.Price), "Apply pricing to a copied stage after creation.");
                if (input.Status.HasValue)
                    context.AddFailure(nameof(input.Status), "Change the status of a copied stage after creation.");
                return;
            }

            if (input.Price is null && input.PricingDate is null)
            {
                context.AddFailure(nameof(input.Price), "Price is required for a manual stage.");
                context.AddFailure(nameof(input.PricingDate), "Pricing date is required for a manual stage.");
            }
            else
            {
                StagePricingRules.Validate(input.Price, input.PricingDate, context.AddFailure);
            }
        });
    }
}
