using Brouj.Application.Common.DTOs;
using Brouj.Domain.Enums;

namespace Brouj.Application.Features.Projects.DTOs;

/// <summary>Explicit Project Dto contract; excludes persistence and credential secrets.</summary>
public sealed class ProjectDto
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public Guid AreaId { get; init; }
    public string? Description { get; init; }
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
    public decimal Size { get; init; }
    public ProjectType ProjectType { get; init; }
    public decimal Price { get; init; }
    public int FloorCount { get; init; }
    public int PlannedUnitCount { get; init; }
    public decimal? NeighborPrice { get; init; }
    public decimal StartingMeterPrice { get; init; }
    public decimal? UnitSavingPercentage { get; set; }
    public DateTimeOffset? DrawDate { get; init; }
    public int? ReservationsWithoutOrderCount { get; init; }
    public int? ReservationsWithPendingOrderCount { get; init; }
    public bool IsGarage { get; init; } = true;
    public decimal? GaragePrice { get; init; } = 0m;
    public PaymentPlanDto? PaymentPlanDto { get; set; }
    public IReadOnlyList<AmenityDto> Amenities { get; set; } = [];
    public IReadOnlyList<ImageMetadataDto> Images { get; set; } = [];
}
