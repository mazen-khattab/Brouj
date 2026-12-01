
namespace Brouj.Application.Features.Units.DTOs;

/// <summary>Explicit Unit List Dto contract; excludes persistence and credential secrets.</summary>
public sealed class UnitListDto
{
    public Guid Id { get; init; }

    public Guid ProjectId { get; init; }

    public string Number { get; init; } = string.Empty;

    public decimal MeterPrice { get; init; }

    public int FloorNumber { get; init; }

    public decimal Size { get; init; }

    public decimal? NeighborMeterPrice { get; init; }

    public decimal TotalPrice { get; init; }

    public decimal? Percentage { get; init; }

    public DateTimeOffset? PricingDate { get; init; }

    public string Trend { get; init; } = string.Empty;

    public double ExcellencePercentage { get; init; }

    public decimal? UnitSavingPercentage { get; init; }

    public int? ReservationsWithoutOrderCount { get; init; }

    public int? ReservationsWithPendingOrderCount { get; init; }

    public DateTimeOffset? FinishingDate { get; set; }

    public IReadOnlyList<UnitStageDto> Stages { get; set; } = [];

    public bool IsAvailable { get; init; }

    public bool IsGarage { get; init; } = true;

    public decimal GaragePrice { get; init; } = 0m;
}
