using System.Data.Common;
using Brouj.Application.Features.Projects.Queries.GetById;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Brouj.Infrastructure.IntegrationTests.SqlServer;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class ProjectReservationCountTests(SqlServerFixture fixture)
{
    [SqlServerFact]
    public async Task Project_detail_counts_non_cancelled_reservations_by_order_status_in_one_projection()
    {
        await using var database = await fixture.CreateDatabaseAsync(applyMigrations: true);
        await using var seed = database.CreateContext();
        var graph = await TestGraph.SeedAsync(seed);
        graph.Project.ProjectType = ProjectType.Initiative;
        var regular = new BaseProject { Area = graph.Area, Name = "Regular", ProjectType = ProjectType.Regular, Size = 10, Price = 500 };
        var regularUnit = new BaseUnit { Project = regular, Number = "U1", Size = 10, MeterPrice = 10 };
        var emptyInitiative = new BaseProject { Area = graph.Area, Name = "Empty", ProjectType = ProjectType.Initiative, Size = 10, Price = 500 };
        seed.BaseProjects.Add(emptyInitiative);

        // The seeded units already have one reservation with a pending order and one without an order.
        var number = 0;
        AddReservation(graph.Unit, ReservationStatus.Confirmed);
        AddReservation(graph.OtherUnit, ReservationStatus.Confirmed, OrderStatus.Pending);
        AddReservation(graph.Unit, ReservationStatus.Cancelled);
        AddReservation(graph.OtherUnit, ReservationStatus.Cancelled, OrderStatus.Pending);
        foreach (var status in new[] { OrderStatus.Processing, OrderStatus.Completed, OrderStatus.Cancelled })
            AddReservation(graph.Unit, ReservationStatus.Confirmed, status);
        AddReservation(regularUnit, ReservationStatus.Processing);
        AddReservation(regularUnit, ReservationStatus.Confirmed, OrderStatus.Pending);
        await seed.SaveChangesAsync();

        var capture = new ReadCommands();
        await using var reader = database.CreateContext(interceptors: [capture]);
        var handler = new GetProjectByIdQueryHandler(reader);
        var initiative = await handler.Handle(new GetProjectByIdQuery { Id = graph.Project.Id }, CancellationToken.None);

        Assert.True(initiative.IsSuccess);
        Assert.Equal(2, initiative.Value.ReservationsWithoutOrderCount);
        Assert.Equal(2, initiative.Value.ReservationsWithPendingOrderCount);
        Assert.Equal(3, capture.Commands.Count);
        Assert.Contains("COUNT(", capture.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[Reservations]", capture.Commands[0]);
        Assert.Contains("[Orders]", capture.Commands[0]);

        var regularDetail = await handler.Handle(new GetProjectByIdQuery { Id = regular.Id }, CancellationToken.None);
        Assert.Null(regularDetail.Value.ReservationsWithoutOrderCount);
        Assert.Null(regularDetail.Value.ReservationsWithPendingOrderCount);

        var emptyDetail = await handler.Handle(new GetProjectByIdQuery { Id = emptyInitiative.Id }, CancellationToken.None);
        Assert.Equal(0, emptyDetail.Value.ReservationsWithoutOrderCount);
        Assert.Equal(0, emptyDetail.Value.ReservationsWithPendingOrderCount);

        void AddReservation(BaseUnit unit, ReservationStatus status, OrderStatus? orderStatus = null)
        {
            var reservation = new Reservation
            {
                Unit = unit,
                Customer = graph.Customer,
                Number = $"Count-R{++number}",
                Status = status,
                ReservationDate = DateTimeOffset.UtcNow
            };
            seed.Reservations.Add(reservation);

            if (orderStatus is OrderStatus value)
            {
                seed.Orders.Add(new Order
                {
                    Reservation = reservation,
                    Number = $"Count-O{number}",
                    Status = value,
                    TotalPrice = 100
                });
            }
        }
    }

    private sealed class ReadCommands : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
