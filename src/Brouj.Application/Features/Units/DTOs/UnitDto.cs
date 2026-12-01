using Brouj.Application.Common.DTOs;

namespace Brouj.Application.Features.Units.DTOs;

/// <summary>Explicit Unit Dto contract; excludes persistence and credential secrets.</summary>
public sealed class UnitDto
{
    public Guid Id { get; init; }
    public Guid ProjectId { get; init; }
    public string Number { get; init; } = string.Empty;
    public decimal MeterPrice { get; init; }
    public int FloorNumber { get; init; }
    public decimal Size { get; init; }
    public double ExcellencePercentage { get; init; }
    public string Trend { get; init; } = string.Empty;
    public decimal? NeighborMeterPrice { get; init; }
    public DateTimeOffset? PricingDate { get; init; }
    public DateTimeOffset? FinishingDate { get; init; }
    public decimal TotalPrice { get; init; }
    public decimal? Percentage { get; init; }
    public decimal? UnitSavingPercentage { get; set; }
    public int? ReservationsWithoutOrderCount { get; init; }
    public int? ReservationsWithPendingOrderCount { get; init; }
    public bool IsAvailable { get; init; }
    public bool IsGarage { get; init; } = true;
    public decimal GaragePrice { get; init; } = 0m;
    public IReadOnlyList<AmenityDto> Amenities { get; set; } = [];
    public IReadOnlyList<ImageMetadataDto> Images { get; set; } = [];
    public IReadOnlyList<UnitPaymentPlanRowDto> PaymentPlan { get; set; } = [];
}
