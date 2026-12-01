
using System.Text.Json.Serialization;

namespace Brouj.Application.Features.Units.DTOs;

/// <summary>Explicit Unit Input contract; excludes persistence and credential secrets.</summary>
public class UnitInput
{
    public string Number { get; init; } = string.Empty;

    public decimal MeterPrice { get; init; }

    public int FloorNumber { get; init; }

    public decimal Size { get; init; }

    [JsonNumberHandling(JsonNumberHandling.Strict)]
    public decimal? ExcellencePercentage { get; init; }

    public string? Trend { get; init; }

    public decimal? NeighborMeterPrice { get; init; }

    public DateTimeOffset? PricingDate { get; init; }
}
