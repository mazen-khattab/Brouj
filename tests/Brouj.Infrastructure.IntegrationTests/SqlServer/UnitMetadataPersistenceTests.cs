using Brouj.Application.Features.Units.Commands.Create;
using Brouj.Application.Features.Units.Commands.Update;
using Brouj.Application.Features.Units.DTOs;
using Brouj.Application.Features.Units.Queries.GetById;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;
using Brouj.Infrastructure.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Brouj.Infrastructure.IntegrationTests.SqlServer;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class UnitMetadataPersistenceTests(SqlServerFixture fixture)
{
    [SqlServerFact]
    public async Task Admin_unit_fields_round_trip_through_the_migrated_schema()
    {
        await using var database = await fixture.CreateDatabaseAsync(applyMigrations: true);
        await using var seed = database.CreateContext();
        var graph = await TestGraph.SeedAsync(seed, reservations: false);
        var project = new BaseProject
        {
            Id = Guid.NewGuid(), AreaId = graph.Area.Id, Name = "Initiative", Size = 100, Price = 1000,
            ProjectType = ProjectType.Initiative
        };
        seed.BaseProjects.Add(project);
        await seed.SaveChangesAsync();

        var date = new DateTimeOffset(2026, 11, 25, 14, 30, 0, TimeSpan.FromHours(2));
        var actor = new TestActor(true, graph.User.Id, null, UserRole.Admin);
        await using var writer = database.CreateContext(actor);
        await using var host = new Part9FeatureHost(writer, actor, new Part9FileStorage(writer));
        var created = await host.SendAsync(new CreateUnitCommand
        {
            ProjectId = project.Id,
            Input = new CreateUnitInput
            {
                Number = "U1", Size = 10, MeterPrice = 10, NeighborMeterPrice = 20,
                Trend = "North", ExcellencePercentage = 12.35m, PricingDate = date
            }
        });
        Assert.True(created.IsSuccess, created.IsFailure ? created.Error.Message : null);

        await using var reader = database.CreateContext();
        var query = new GetUnitByIdQuery { Id = created.Value, ProjectId = project.Id };
        var handler = new GetUnitByIdQueryHandler(reader, NullLogger<GetUnitByIdQueryHandler>.Instance);
        var initial = (await handler.Handle(query, CancellationToken.None)).Value;
        Assert.Equal("North", initial.Trend);
        Assert.Equal(12.35, initial.ExcellencePercentage);
        Assert.True(date.EqualsExact(initial.PricingDate!.Value));

        var correctedDate = date.AddDays(-1);
        writer.ChangeTracker.Clear();
        var updated = await host.SendAsync(new UpdateUnitCommand
        {
            Id = created.Value, ProjectId = project.Id,
            Input = new UnitInput
            {
                Number = "U1", Size = 10, MeterPrice = 10, NeighborMeterPrice = 20,
                Trend = "East", ExcellencePercentage = 80.01m, PricingDate = correctedDate
            }
        });
        Assert.True(updated.IsSuccess, updated.IsFailure ? updated.Error.Message : null);

        var saved = await reader.BaseUnits.AsNoTracking().Include(unit => unit.InitiativeUnit)
            .SingleAsync(unit => unit.Id == created.Value);
        Assert.Equal("East", saved.Trend);
        Assert.Equal(80.01, saved.ExcellencePercentage);
        Assert.True(correctedDate.EqualsExact(saved.InitiativeUnit!.PricingDate));
    }
}
