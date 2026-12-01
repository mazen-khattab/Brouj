using Brouj.Application.Features.TimePlans.DTOs;

namespace Brouj.Application.Features.TimePlans.Services;

internal static class StagePricingRules
{
    public static void Validate(decimal? price, DateTimeOffset? pricingDate, Action<string, string> addFailure)
    {
        if (price.HasValue != pricingDate.HasValue)
        {
            addFailure(price.HasValue ? nameof(StageUpdateInput.PricingDate) : nameof(StageUpdateInput.Price),
                "Price and pricing date must be provided together.");
        }

        if (price is decimal amount && (amount < 0m || amount > 999_999_999_999_999.9999m || amount.Scale > 4))
        {
            addFailure(nameof(StageUpdateInput.Price), "Price must be nonnegative with up to 15 whole and four fractional digits.");
        }

        if (pricingDate == default(DateTimeOffset))
        {
            addFailure(nameof(StageUpdateInput.PricingDate), "Pricing date must be later than the minimum timestamp.");
        }
    }
}
