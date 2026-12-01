using Brouj.Application.Features.Units.Queries.GetByProject;
using Brouj.Application.UnitTests.Features.Support;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;

namespace Brouj.Application.UnitTests.Features;

public sealed class UnitListQueryTests
{
    [Theory]
    [InlineData(80, 100, 20)]
    [InlineData(100, 100, 0)]
    [InlineData(120, 100, -20)]
    public async Task Initiative_fields_use_the_units_neighbor_price(int meterPrice, int neighborPrice, int expectedSaving)
    {
        using var fixture = new FeatureHarness();
        var unit = fixture.Unit(ProjectType.Initiative);
        unit.MeterPrice = meterPrice;
        unit.Trend = "North";
        unit.ExcellencePercentage = 12.5;
        unit.Project.InitiativeProject = new InitiativeProject { ProjectId = unit.ProjectId, NeighborPrice = 5000m };
        unit.InitiativeUnit = new InitiativeUnit
        {
            UnitId = unit.Id,
            NeighborMeterPrice = neighborPrice,
            Percentage = 7.5m,
            PricingDate = fixture.Clock.GetUtcNow()
        };

        var result = await fixture.SendAsync(new GetUnitsByProjectQuery { ProjectId = unit.ProjectId }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var dto = Assert.Single(result.Value.Items);
        Assert.Equal(unit.InitiativeUnit.PricingDate, dto.PricingDate);
        Assert.Equal("North", dto.Trend);
        Assert.Equal(12.5, dto.ExcellencePercentage);
        Assert.Equal((decimal)expectedSaving, dto.UnitSavingPercentage);
        Assert.Equal(7.5m, dto.Percentage);
        Assert.Equal((decimal)neighborPrice, dto.NeighborMeterPrice);
        Assert.Equal(unit.Size * meterPrice, dto.TotalPrice);
        Assert.Null(dto.FinishingDate);
        Assert.Empty(dto.Stages);
        Assert.Equal(0, fixture.Db.SaveCount);
    }

    [Fact]
    public async Task Saving_percentage_keeps_decimal_precision()
    {
        using var fixture = new FeatureHarness();
        var unit = fixture.Unit(ProjectType.Initiative);
        unit.MeterPrice = 2m;
        unit.InitiativeUnit = new InitiativeUnit { UnitId = unit.Id, NeighborMeterPrice = 3m };

        var result = await fixture.SendAsync(new GetUnitsByProjectQuery { ProjectId = unit.ProjectId }, CancellationToken.None);

        Assert.Equal(33.333333333333333333333333330m, Assert.Single(result.Value.Items).UnitSavingPercentage);
    }

    [Theory]
    [InlineData(ProjectType.Regular)]
    [InlineData(ProjectType.Initiative)]
    public async Task Missing_or_zero_neighbor_price_returns_null_savings(ProjectType type)
    {
        using var fixture = new FeatureHarness();
        var unit = fixture.Unit(type);
        if (type == ProjectType.Initiative)
        {
            unit.InitiativeUnit = new InitiativeUnit { UnitId = unit.Id, NeighborMeterPrice = 0m };
        }

        var result = await fixture.SendAsync(new GetUnitsByProjectQuery { ProjectId = unit.ProjectId }, CancellationToken.None);

        var dto = Assert.Single(result.Value.Items);
        Assert.Null(dto.UnitSavingPercentage);
        if (type == ProjectType.Regular)
        {
            Assert.Null(dto.PricingDate);
            Assert.Null(dto.NeighborMeterPrice);
        }
    }

    [Theory]
    [InlineData(ProjectType.Regular)]
    [InlineData(ProjectType.Initiative)]
    public async Task Project_plan_provides_delivery_date_and_ordered_raw_stage_prices_for_every_unit(ProjectType type)
    {
        using var fixture = new FeatureHarness();
        var first = fixture.Unit(type);
        first.InitiativeUnit = type == ProjectType.Initiative
            ? new InitiativeUnit { UnitId = first.Id, NeighborMeterPrice = 100m, Percentage = 5m }
            : null;
        fixture.Db.BaseUnits.Add(new BaseUnit
        {
            Id = Guid.NewGuid(), ProjectId = first.ProjectId, Project = first.Project, Number = "U2"
        });
        var plan = new TimePlan
        {
            Id = Guid.NewGuid(), ProjectId = first.ProjectId, DeliveryDate = fixture.Clock.GetUtcNow().AddYears(2)
        };
        plan.TimePlanStages =
        [
            new TimePlanStage { Id = Guid.Parse("00000000-0000-0000-0000-000000000003"), SortOrder = 2, Name = "Last", Price = 500m },
            new TimePlanStage { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), SortOrder = 1, Name = "Unpriced", Price = 0m },
            new TimePlanStage { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), SortOrder = 1, Name = "First", Price = 123.4567m }
        ];
        fixture.Db.TimePlans.Add(plan);
        var otherUnit = fixture.Unit();
        fixture.Db.TimePlans.Add(new TimePlan
        {
            Id = Guid.NewGuid(), ProjectId = otherUnit.ProjectId,
            TimePlanStages = [new TimePlanStage { Name = "Other project's stage", Price = 999m }]
        });

        var result = await fixture.SendAsync(new GetUnitsByProjectQuery { ProjectId = first.ProjectId }, CancellationToken.None);

        Assert.Equal(2, result.Value.Items.Count);
        Assert.All(result.Value.Items, dto =>
        {
            Assert.Equal(plan.DeliveryDate, dto.FinishingDate);
            Assert.Equal(new[] { "First", "Unpriced", "Last" }, dto.Stages.Select(stage => stage.StageName));
            Assert.Equal(new[] { 123.4567m, 0m, 500m }, dto.Stages.Select(stage => stage.StagePrice));
        });
        Assert.Equal(0, fixture.Db.SaveCount);
    }

    [Fact]
    public async Task Plan_without_stages_returns_delivery_date_and_empty_array()
    {
        using var fixture = new FeatureHarness();
        var unit = fixture.Unit();
        var due = fixture.Clock.GetUtcNow().AddYears(1);
        fixture.Db.TimePlans.Add(new TimePlan { Id = Guid.NewGuid(), ProjectId = unit.ProjectId, DeliveryDate = due });

        var result = await fixture.SendAsync(new GetUnitsByProjectQuery { ProjectId = unit.ProjectId }, CancellationToken.None);

        var dto = Assert.Single(result.Value.Items);
        Assert.Equal(due, dto.FinishingDate);
        Assert.Empty(dto.Stages);
    }

    [Fact]
    public async Task Search_and_pagination_keep_project_filter_and_total_count()
    {
        using var fixture = new FeatureHarness();
        var unit = fixture.Unit();
        unit.Number = "Match-1";
        fixture.Db.BaseUnits.AddRange(
            new BaseUnit { Id = Guid.NewGuid(), ProjectId = unit.ProjectId, Number = "Match-2" },
            new BaseUnit { Id = Guid.NewGuid(), ProjectId = unit.ProjectId, Number = "Excluded" });
        fixture.Unit().Number = "Match-other-project";

        var result = await fixture.SendAsync(new GetUnitsByProjectQuery
        {
            ProjectId = unit.ProjectId, Search = " Match ", PageNumber = 2, PageSize = 1
        }, CancellationToken.None);
        var empty = await fixture.SendAsync(new GetUnitsByProjectQuery
        {
            ProjectId = unit.ProjectId, Search = "Match", PageNumber = 3, PageSize = 1
        }, CancellationToken.None);

        Assert.Equal("Match-2", Assert.Single(result.Value.Items).Number);
        Assert.Equal(2, result.Value.TotalCount);
        Assert.Equal(2, result.Value.PageNumber);
        Assert.Equal(2, result.Value.TotalPages);
        Assert.Empty(empty.Value.Items);
        Assert.Equal(2, empty.Value.TotalCount);
    }
}
