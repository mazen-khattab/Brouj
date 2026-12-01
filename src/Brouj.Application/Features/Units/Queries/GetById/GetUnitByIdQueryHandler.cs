using Brouj.Application.Abstractions.Persistence;
using Brouj.Application.Common.DTOs;
using Brouj.Application.Common.Models;
using Brouj.Application.Features.Units.DTOs;
using Brouj.Application.Features.Units.Errors;
using Brouj.Domain.Enums;
using Brouj.Domain.Extensions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel.DataAnnotations;

namespace Brouj.Application.Features.Units.Queries.GetById;

public sealed class GetUnitByIdQueryHandler : IRequestHandler<GetUnitByIdQuery, Result<UnitDto>>
{
    private readonly IApplicationDbContext _db;
    private readonly ILogger<GetUnitByIdQueryHandler> _logger;

    public GetUnitByIdQueryHandler(
        IApplicationDbContext db,
        ILogger<GetUnitByIdQueryHandler> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<Result<UnitDto>> Handle(GetUnitByIdQuery request, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Fetching unit {UnitId} in project {ProjectId}.", request.Id, request.ProjectId);

        var query = from unit in _db.BaseUnits.AsNoTracking()
                    where unit.Id == request.Id && unit.ProjectId == request.ProjectId
                    let hasInitiativePricing = unit.InitiativeUnit != null && _db.BaseProjects.Any(project =>
                        project.Id == unit.ProjectId && project.ProjectType == ProjectType.Initiative)
                    select new UnitDto
                    {
                        Id = unit.Id,
                        ProjectId = unit.ProjectId,
                        Number = unit.Number,
                        MeterPrice = unit.MeterPrice,
                        FloorNumber = unit.FloorNumber,
                        Size = unit.Size,
                        ExcellencePercentage = unit.ExcellencePercentage,
                        Trend = unit.Trend,
                        TotalPrice = decimal.Ceiling(unit.Size * unit.MeterPrice * 100m) / 100m,
                        NeighborMeterPrice = hasInitiativePricing ? unit.InitiativeUnit!.NeighborMeterPrice : null,
                        PricingDate = hasInitiativePricing ? unit.InitiativeUnit!.PricingDate : null,
                        Percentage = hasInitiativePricing ? unit.InitiativeUnit!.Percentage : null,
                        IsAvailable = !unit.Reservations.Any(reservation => reservation.Order != null &&
                            reservation.Order.Status != OrderStatus.Pending && reservation.Order.Status != OrderStatus.Cancelled),
                        FinishingDate = unit.Project != null && unit.Project.TimePlan != null ? unit.Project.TimePlan.DeliveryDate : null,
                        UnitSavingPercentage = !hasInitiativePricing || unit.InitiativeUnit!.NeighborMeterPrice == 0m
                            ? null
                            : (unit.InitiativeUnit.NeighborMeterPrice - unit.MeterPrice) / unit.InitiativeUnit.NeighborMeterPrice * 100m,
                        ReservationsWithoutOrderCount = hasInitiativePricing ? 
                            unit.Reservations.Count(reservation => reservation.Status == ReservationStatus.Processing && !_db.Orders.Any(order => order.ReservationId == reservation.Id)) 
                            : null,
                        ReservationsWithPendingOrderCount = hasInitiativePricing ?
                            unit.Reservations.Count(reservation => reservation.Status == ReservationStatus.Confirmed && _db.Orders.Any(order => order.ReservationId == reservation.Id && order.Status == OrderStatus.Pending))
                            : null,
                    };

        var dto = await query.SingleOrDefaultAsync(cancellationToken);

        if (dto is null)
        {
            _logger.LogWarning("Unit {UnitId} was not found in project {ProjectId}.", request.Id, request.ProjectId);

            return Result<UnitDto>.Failure(UnitErrors.NotFound);
        }

        _logger.LogDebug(
            "Unit {UnitId} found in project {ProjectId}; loading amenities, images, and {PaymentPlanType} payment plan.",
            dto.Id,
            dto.ProjectId,
            dto.Percentage is not null ? "initiative stage" : "regular installment");

        // Load independent child collections separately to avoid a cartesian product.
        dto.Amenities = await _db.UnitAmenities.AsNoTracking()
            .Where(amenity => amenity.UnitId == request.Id)
            .OrderBy(amenity => amenity.Name).ThenBy(amenity => amenity.Id)
            .Select(amenity => new AmenityDto { Name = amenity.Name, Value = amenity.Value })
            .ToArrayAsync(cancellationToken);

        dto.Images = await _db.UnitImages.AsNoTracking()
            .Where(image => image.UnitId == request.Id).OrderBy(image => image.Id)
            .Select(image => new ImageMetadataDto { Id = image.Id, ImagePath = image.ImagePath, AltText = image.AltText })
            .ToArrayAsync(cancellationToken);

        dto.PaymentPlan = dto.Percentage is decimal percentage
            ? await GetStagePaymentsAsync(dto.ProjectId, percentage, cancellationToken)
            : await GetInstallmentsAsync(dto, cancellationToken);

        _logger.LogInformation(
            "Successfully retrieved unit {UnitId} in project {ProjectId} with {AmenityCount} amenities, {ImageCount} images, and {PaymentPlanCount} payment plan items.",
            dto.Id,
            dto.ProjectId,
            dto.Amenities.Count,
            dto.Images.Count,
            dto.PaymentPlan.Count);

        return Result<UnitDto>.Success(dto);
    }

    private async Task<InitiativeStagePaymentDto[]> GetStagePaymentsAsync(Guid projectId, decimal percentage, CancellationToken cancellationToken)
    {
        var stages = await _db.TimePlanStages
            .AsNoTracking()
            .Where(stage => _db.TimePlans.Any(plan => plan.Id == stage.TimePlanId && plan.ProjectId == projectId))
            .OrderBy(stage => stage.SortOrder)
            .Select(stage => new { stage.Id, stage.Name, stage.Price, stage.PricingDate })
            .ToArrayAsync(cancellationToken);

        return stages.Select(stage => new InitiativeStagePaymentDto
        {
            StageId = stage.Id,
            StageName = stage.Name,
            UnitPercentage = percentage,
            StageCost = stage.PricingDate == default
                ? null
                : decimal.Round(stage.Price * percentage / 100m, 4, MidpointRounding.AwayFromZero)
        }).ToArray();
    }

    private async Task<UnitPaymentInstallmentDto[]> GetInstallmentsAsync(UnitDto unit, CancellationToken cancellationToken) =>
        await _db.UnitPaymentInstallments
            .AsNoTracking()
            .Where(installment => installment.UnitId == unit.Id && _db.BaseProjects.Any(project =>
                project.Id == unit.ProjectId && project.ProjectType == ProjectType.Regular))
            .OrderBy(installment => installment.InstallmentNumber)
            .Select(installment => new UnitPaymentInstallmentDto
            {
                InstallmentName = installment.InstallmentName.ToDatabaseString(),
                InstallmentNumber = installment.InstallmentNumber,
                InstallmentPercentage = installment.InstallmentPercentage,
                InstallmentPeriodMonths = installment.InstallmentPeriodMonths
            })
            .ToArrayAsync(cancellationToken);

}
