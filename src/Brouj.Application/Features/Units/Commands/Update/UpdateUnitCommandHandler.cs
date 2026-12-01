using Brouj.Application.Abstractions.Persistence;
using Brouj.Application.Common.Models;
using Brouj.Application.Common.Utils;
using Brouj.Application.Features.Units.Errors;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Brouj.Application.Features.Units.Commands.Update;

public sealed class UpdateUnitCommandHandler : IRequestHandler<UpdateUnitCommand, Result<Guid>>
{
    private readonly IApplicationDbContext _db;

    public UpdateUnitCommandHandler(IApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<Result<Guid>> Handle(UpdateUnitCommand request, CancellationToken cancellationToken)
    {
        var project = await _db.BaseProjects.AsNoTracking()
            .SingleOrDefaultAsync(project => project.Id == request.ProjectId, cancellationToken);

        if (project is null)
        {
            return Result<Guid>.Failure(UnitErrors.Conflict("The selected project does not exist."));
        }

        // Compare the submitted meter price with the stored price under the same lock as the write.
        await _db.LockUnitAsync(request.Id, cancellationToken);
        var entity = await _db.BaseUnits.SingleOrDefaultAsync(unit => unit.Id == request.Id && unit.ProjectId == request.ProjectId, cancellationToken);

        if (entity is null)
        {
            return Result<Guid>.Failure(UnitErrors.NotFound);
        }

        var total = Pricing.Total(request.Input.Size, request.Input.MeterPrice);
        var isInitiative = project.ProjectType == ProjectType.Initiative;

        if (isInitiative && (project.Price <= 0 || total > project.Price || request.Input.NeighborMeterPrice is null))
        {
            return Result<Guid>.Failure(UnitErrors.Validation("Initiative units require a display neighbor price and a percentage between 0 and 100."));
        }

        if (!isInitiative && request.Input.NeighborMeterPrice is not null)
        {
            return Result<Guid>.Failure(UnitErrors.Validation("Neighbor meter price applies only to initiative units."));
        }

        if (!isInitiative && request.Input.PricingDate is not null)
        {
            return Result<Guid>.Failure(UnitErrors.Validation("Pricing date applies only to initiative units."));
        }

        if (await _db.BaseUnits.AsNoTracking().AnyAsync(unit => unit.ProjectId == project.Id && unit.Id != entity.Id && unit.Number == request.Input.Number.Trim(), cancellationToken))
        {
            return Result<Guid>.Failure(UnitErrors.Conflict("The unit number is already used in this project."));
        }

        var initiative = isInitiative
            ? await _db.InitiativeUnits.SingleOrDefaultAsync(unit => unit.UnitId == entity.Id, cancellationToken)
            : null;
        var requiresPricingDate = isInitiative && (initiative is null || entity.MeterPrice != request.Input.MeterPrice);

        if (requiresPricingDate && request.Input.PricingDate is null)
        {
            return Result<Guid>.Failure(UnitErrors.Validation("Pricing date is required when setting or changing an initiative unit's meter price."));
        }

        entity.Number = request.Input.Number.Trim();
        entity.MeterPrice = request.Input.MeterPrice;
        entity.FloorNumber = request.Input.FloorNumber;
        entity.Size = request.Input.Size;
        entity.ExcellencePercentage = (double?)request.Input.ExcellencePercentage ?? entity.ExcellencePercentage;
        entity.Trend = request.Input.Trend?.Trim() ?? entity.Trend;

        if (isInitiative)
        {
            if (initiative is null)
            {
                initiative = new InitiativeUnit { UnitId = entity.Id, Unit = entity };
                _db.InitiativeUnits.Add(initiative);
            }

            if (requiresPricingDate)
            {
                initiative.NeighborMeterPrice = request.Input.NeighborMeterPrice!.Value;
                initiative.Percentage = Pricing.Percentage(total, project.Price);
            }

            if (request.Input.PricingDate is DateTimeOffset pricingDate)
            {
                initiative.PricingDate = pricingDate;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<Guid>.Success(entity.Id);
    }
}
