using Brouj.Application.Abstractions.Persistence;
using Brouj.Application.Common.DTOs;
using Brouj.Application.Common.Models;
using Brouj.Application.Features.Projects.DTOs;
using Brouj.Application.Features.Projects.Errors;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Runtime.InteropServices;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Brouj.Application.Features.Projects.Queries.GetById;

public sealed class GetProjectByIdQueryHandler : IRequestHandler<GetProjectByIdQuery, Result<ProjectDto>>
{
    private readonly IApplicationDbContext _db;

    public GetProjectByIdQueryHandler(IApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<Result<ProjectDto>> Handle(GetProjectByIdQuery request, CancellationToken cancellationToken)
    {
        var projectReservations =
            from reservation in _db.Reservations
            join unit in _db.BaseUnits on reservation.UnitId equals unit.Id
            where unit.ProjectId == request.Id && reservation.Status != ReservationStatus.Cancelled
            select reservation;

        var paymentRows =
            from payment in _db.UnitPaymentInstallments
            join unit in _db.BaseUnits on payment.UnitId equals unit.Id
            where unit.ProjectId == request.Id
            // SQL Server needs a bounded decimal for the cent-rounded total to retain the percentage's full scale.
            let total = Convert.ToDecimal(decimal.Ceiling(unit.Size * unit.MeterPrice * 100m) / 100m)
            select new
            {
                payment.InstallmentName,
                payment.InstallmentPeriodMonths,
                Amount = (decimal?)(total * payment.InstallmentPercentage / 100m)
            };

        var baseProject = await _db.BaseProjects
            .AsNoTracking()
            .Where(project => project.Id == request.Id)
            .Select(project => new
            {
                dto = new ProjectDto
                {
                    Id = project.Id,
                    Name = project.Name,
                    AreaId = project.AreaId,
                    Description = project.Description,
                    Latitude = project.Latitude,
                    Longitude = project.Longitude,
                    Size = project.Size,
                    ProjectType = project.ProjectType,
                    Price = project.Price,
                    FloorCount = project.FloorCount,
                    PlannedUnitCount = project.PlannedUnitCount,
                    NeighborPrice = project.InitiativeProject == null ? null : project.InitiativeProject.NeighborPrice,
                    DrawDate = project.InitiativeProject == null ? null : project.InitiativeProject.DrawDate,
                    ReservationsWithoutOrderCount = project.ProjectType == ProjectType.Initiative
                        ? projectReservations.Count(reservation => !_db.Orders.Any(order => order.ReservationId == reservation.Id))
                        : null,
                    ReservationsWithPendingOrderCount = project.ProjectType == ProjectType.Initiative
                        ? projectReservations.Count(reservation => _db.Orders.Any(order =>
                            order.ReservationId == reservation.Id && order.Status == OrderStatus.Pending))
                        : null,
                    StartingMeterPrice = !project.BaseUnits.Any() ? 0 : project.BaseUnits.Min(unit => unit.MeterPrice),
                },
                AvgMeterPrice = !project.BaseUnits.Any() ? 0 : project.BaseUnits.Average(unit => unit.MeterPrice),

                Downpayment = project.ProjectType == ProjectType.Regular
                    ? paymentRows.Where(row => row.InstallmentName == InstallmentType.Downpayment).Min(row => row.Amount)
                    : null,
                Installment = project.ProjectType == ProjectType.Regular
                    ? paymentRows.Where(row => row.InstallmentName == InstallmentType.Installment).Min(row => row.Amount)
                    : null,
                RepaymentPeriod = project.ProjectType == ProjectType.Regular
                    ? paymentRows.Max(row => (int?)row.InstallmentPeriodMonths)
                    : null
            }).SingleOrDefaultAsync(cancellationToken);

        if (baseProject is null)
        {
            return Result<ProjectDto>.Failure(ProjectErrors.NotFound);
        }

        var dto = baseProject.dto;

        if (baseProject.Downpayment is decimal downpayment &&
            baseProject.Installment is decimal installment &&
            baseProject.RepaymentPeriod is int repaymentPeriod)
        {
            dto.PaymentPlanDto = new PaymentPlanDto
            {
                DownpaymentStartFrom = downpayment,
                InstallmentStartFrom = installment,
                RepaymentPeriod = repaymentPeriod
            };
        }

        if (dto.ProjectType == ProjectType.Initiative && dto.NeighborPrice > 0)
        {
            var diff = Math.Abs((dto.NeighborPrice ?? 0) - baseProject.AvgMeterPrice);
            dto.UnitSavingPercentage = diff > 0 && dto.NeighborPrice > 0 ? (diff / dto.NeighborPrice * 100) : 0m;
        }

        // Load independent child collections separately to avoid a cartesian product.
        dto.Amenities = await _db.ProjectAmenities
            .AsNoTracking()
            .Where(amenity => amenity.ProjectId == request.Id)
            .OrderBy(amenity => amenity.Name)
            .ThenBy(amenity => amenity.Id)
            .Select(amenity => new AmenityDto { Name = amenity.Name, Value = amenity.Value })
            .ToArrayAsync(cancellationToken);

        dto.Images = await _db.ProjectImages
            .AsNoTracking()
            .Where(image => image.ProjectId == request.Id)
            .OrderBy(image => image.Id)
            .Select(image => new ImageMetadataDto { Id = image.Id, ImagePath = image.ImagePath, AltText = image.AltText })
            .ToArrayAsync(cancellationToken);

        return Result<ProjectDto>.Success(dto);
    }
}


//SELECT TOP(2) [b].[Id], [b].[Name], [b].[AreaId], [b].[Description], [b].[Latitude], [b].[Longitude], [b].[Size], [b].[ProjectType], [b].[Price], [b].[FloorCount], [b].[PlannedUnitCount], [i].[NeighborPrice], [i].[DrawDate], CASE
//          WHEN[b].[ProjectType] = 'initiative' THEN(
//              SELECT COUNT(*)
//              FROM [Reservations] AS [r]
//              INNER JOIN[BaseUnits] AS [b0] ON[r].[UnitId] = [b0].[Id]
//              LEFT JOIN [Orders] AS[o] ON [r].[Id] = [o].[ReservationId]
//              WHERE[b0].[ProjectId] = @request_Id AND[r].[Status] <> 'cancelled' AND[o].[Id] IS NULL)
//      END AS[ReservationsWithoutOrderCount], CASE
//          WHEN[b].[ProjectType] = 'initiative' THEN(
//              SELECT COUNT(*)
//              FROM [Reservations] AS [r0]
//              INNER JOIN[BaseUnits] AS [b1] ON[r0].[UnitId] = [b1].[Id]
//              WHERE[b1].[ProjectId] = @request_Id AND[r0].[Status] <> 'cancelled' AND EXISTS (
//                  SELECT 1
//                  FROM[Orders] AS [o0]
//                  WHERE [o0].[ReservationId] = [r0].[Id] AND[o0].[Status] = 'pending'))
//      END AS[ReservationsWithPendingOrderCount], CASE
//          WHEN NOT EXISTS(
//              SELECT 1
//              FROM[BaseUnits] AS [b2]
//              WHERE [b].[Id] = [b2].[ProjectId]) THEN 0.0
//          ELSE(
//              SELECT MIN([b3].[MeterPrice])
//              FROM[BaseUnits] AS[b3]
//              WHERE[b].[Id] = [b3].[ProjectId])
//      END AS[StartingMeterPrice], CASE
//          WHEN NOT EXISTS(
//              SELECT 1
//              FROM[BaseUnits] AS [b4]
//              WHERE [b].[Id] = [b4].[ProjectId]) THEN 0.0
//          ELSE(
//              SELECT AVG([b5].[MeterPrice])
//              FROM[BaseUnits] AS[b5]
//              WHERE[b].[Id] = [b5].[ProjectId])
//      END AS[AvgMeterPrice], CASE
//          WHEN[b].[ProjectType] = 'regular' THEN(
//              SELECT MIN((CONVERT(decimal(18, 2), CEILING([b6].[Size] *[b6].[MeterPrice] * 100.0) / 100.0) *[u].[InstallmentPercentage]) / 100.0)
//              FROM[UnitPaymentInstallments] AS[u]
//              INNER JOIN[BaseUnits] AS[b6] ON[u].[UnitId] = [b6].[Id]
//WHERE[b6].[ProjectId] = @request_Id AND[u].[InstallmentName] = N'Downpayment')
//      END AS[Downpayment], CASE
//          WHEN[b].[ProjectType] = 'regular' THEN(
//              SELECT MIN((CONVERT(decimal(18, 2), CEILING([b7].[Size] *[b7].[MeterPrice] * 100.0) / 100.0) *[u0].[InstallmentPercentage]) / 100.0)
//              FROM[UnitPaymentInstallments] AS[u0]
//              INNER JOIN[BaseUnits] AS[b7] ON[u0].[UnitId] = [b7].[Id]
//WHERE[b7].[ProjectId] = @request_Id AND[u0].[InstallmentName] = N'Installment')
//      END AS[Installment], CASE
//          WHEN[b].[ProjectType] = 'regular' THEN(
//              SELECT MAX([u1].[InstallmentPeriodMonths])
//              FROM[UnitPaymentInstallments] AS[u1]
//              INNER JOIN[BaseUnits] AS[b8] ON[u1].[UnitId] = [b8].[Id]
//WHERE[b8].[ProjectId] = @request_Id)
//      END AS[RepaymentPeriod]
//      FROM[BaseProjects] AS[b]
//      LEFT JOIN[InitiativeProjects] AS[i] ON[b].[Id] = [i].[ProjectId]
//WHERE[b].[Id] = @request_Id