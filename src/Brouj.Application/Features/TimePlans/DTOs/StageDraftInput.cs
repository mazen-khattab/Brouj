
using System.Text.Json.Serialization;
using Brouj.Application.Features.TimePlans.Serialization;
using Brouj.Domain.Enums;

namespace Brouj.Application.Features.TimePlans.DTOs;

public sealed class StageDraftInput : TemplateStageDraftInput
{
    [JsonConverter(typeof(StagePriceJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Price { get; init; }

    [JsonConverter(typeof(StagePricingDateJsonConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? PricingDate { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TimePlanStageStatus? Status { get; init; }
}
