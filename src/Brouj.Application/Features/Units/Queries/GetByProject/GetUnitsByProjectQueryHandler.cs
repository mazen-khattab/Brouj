using Brouj.Application.Abstractions.Persistence;
using Brouj.Application.Common.Models;
using Brouj.Application.Common.Utils;
using Brouj.Application.Features.Units.DTOs;
using Brouj.Domain.Enums;
using Brouj.Domain.Extensions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Brouj.Application.Features.Units.Queries.GetByProject;

public sealed class GetUnitsByProjectQueryHandler : IRequestHandler<GetUnitsByProjectQuery, Result<PaginationResult<UnitListDto>>>
{
    private readonly IApplicationDbContext _db;

    public GetUnitsByProjectQueryHandler(IApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<Result<PaginationResult<UnitListDto>>> Handle(GetUnitsByProjectQuery request, CancellationToken cancellationToken)
    {
        var query = _db.BaseUnits.AsNoTracking().Where(unit => unit.ProjectId == request.ProjectId);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = query.Where(unit => unit.Number.Contains(request.Search.Trim()));
        }

        var page = await Paging.ToPageAsync(query.OrderBy(unit => unit.Number).ThenBy(unit => unit.Id).Select(unit => new UnitListDto
        {
            Id = unit.Id,
            ProjectId = unit.ProjectId,
            Number = unit.Number,
            MeterPrice = unit.MeterPrice,
            FloorNumber = unit.FloorNumber,
            Size = unit.Size,
            TotalPrice = decimal.Ceiling(unit.Size * unit.MeterPrice * 100m) / 100m,
            NeighborMeterPrice = unit.InitiativeUnit == null ? null : unit.InitiativeUnit.NeighborMeterPrice,
            Percentage = unit.InitiativeUnit == null ? null : unit.InitiativeUnit.Percentage,
            PricingDate = unit.InitiativeUnit != null && _db.BaseProjects.Any(project =>
                project.Id == unit.ProjectId && project.ProjectType == ProjectType.Initiative)
                ? unit.InitiativeUnit.PricingDate : null,
            Trend = unit.Trend,
            ExcellencePercentage = unit.ExcellencePercentage,
            ReservationsWithoutOrderCount = unit.InitiativeUnit == null ? null : unit.Reservations.Count(reservation => reservation.Status == ReservationStatus.Processing && !_db.Orders.Any(order => order.ReservationId == reservation.Id)),
            ReservationsWithPendingOrderCount = unit.InitiativeUnit == null ? null : unit.Reservations.Count(reservation => reservation.Status == ReservationStatus.Confirmed && _db.Orders.Any(order => order.ReservationId == reservation.Id && order.Status == OrderStatus.Pending)),
            UnitSavingPercentage = unit.InitiativeUnit == null || unit.InitiativeUnit.NeighborMeterPrice == 0m
                ? null
                : (unit.InitiativeUnit.NeighborMeterPrice - unit.MeterPrice) / unit.InitiativeUnit.NeighborMeterPrice * 100m,
            IsAvailable = !unit.Reservations.Any(reservation => reservation.Order != null &&
                reservation.Order.Status != OrderStatus.Pending)
        }), request.PageNumber, request.PageSize, cancellationToken);

        if (page.Items.Count > 0)
        {
            // Every unit on this page belongs to the same project, so load its plan once.
            var plan = await _db.TimePlans.AsNoTracking()
                .Where(plan => plan.ProjectId == request.ProjectId)
                .Select(plan => new
                {
                    plan.DeliveryDate,
                    Stages = plan.TimePlanStages
                        .OrderBy(stage => stage.SortOrder)
                        .ThenBy(stage => stage.Id)
                        .Select(stage => new UnitStageDto
                        {
                            StageName = stage.Name,
                            StagePrice = stage.Price, 
                            IsCompleted = stage.Status.Equals(TimePlanStageStatus.Completed)
                        })
                        .ToArray()
                })
                .SingleOrDefaultAsync(cancellationToken);

            if (plan is not null)
            {
                foreach (var unit in page.Items)
                {
                    unit.FinishingDate = plan.DeliveryDate;
                    unit.Stages = plan.Stages;
                }
            }
        }

        return Result<PaginationResult<UnitListDto>>.Success(page);
    }
}
