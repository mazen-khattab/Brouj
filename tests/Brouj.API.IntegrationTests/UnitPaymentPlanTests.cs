using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Brouj.API.IntegrationTests.Support;
using Brouj.Application.Common.Models;
using Brouj.Application.Features.Units.DTOs;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;

namespace Brouj.API.IntegrationTests;

public sealed class UnitPaymentPlanTests
{
    [Fact]
    public async Task Creation_and_public_detail_keep_plans_separate_and_ordered()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Regular);
        var first = await CreateAsync(factory, client, project, "U1", [
            Installment(3, 66.6667m, 12),
            Installment(1, 33.3333m, 0, "  Downpayment  ")
        ]);
        var second = await CreateAsync(factory, client, project, "U2", [Installment(1, 100m, 0, "Deposit")]);

        var firstPlan = (await GetAsync(client, first, project.Id)).PaymentPlan;
        Assert.Equal([1, 3], firstPlan.Select(row => row.InstallmentNumber));
        Assert.Equal(["Downpayment", "Installment"], firstPlan.Select(row => row.InstallmentName));
        Assert.Equal(33.3333m, firstPlan[0].InstallmentPercentage);
        Assert.Equal(0, firstPlan[0].InstallmentPeriodMonths);
        var secondRow = Assert.Single((await GetAsync(client, second, project.Id)).PaymentPlan);
        Assert.Equal("Deposit", secondRow.InstallmentName);
        Assert.Equal(100m, secondRow.InstallmentPercentage);
        var firstRow = (await ReadDataAsync(client, DetailRoute(first, project.Id))).GetProperty("paymentPlan")[0];
        Assert.Equal(4, firstRow.EnumerateObject().Count());

        using var wrongProject = await client.GetAsync(DetailRoute(first, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, wrongProject.StatusCode);

        var summary = (await ReadDataAsync(client, $"/api/v1/projects/{project.Id}")).GetProperty("paymentPlanDto");
        Assert.Equal(333.333m, summary.GetProperty("downpaymentStartFrom").GetDecimal());
        Assert.Equal(666.667m, summary.GetProperty("installmentStartFrom").GetDecimal());
        Assert.Equal(12, summary.GetProperty("repaymentPeriod").GetInt32());
    }

    [Theory]
    [InlineData(95, "percentages must total 100%. The submitted total is 95%.")]
    [InlineData(105, "percentages must total 100%. The submitted total is 105%.")]
    public async Task Incorrect_totals_return_the_total_and_save_nothing(int total, string message)
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Regular);

        using var response = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(project), new
        {
            number = "U1",
            size = 10,
            meterPrice = 100,
            paymentPlan = new[] { Installment(1, 50, 0), Installment(2, total - 50, 3) }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(message, await response.Content.ReadAsStringAsync());
        Assert.Empty(factory.Database.BaseUnits);
        Assert.Empty(factory.Database.UnitPaymentInstallments);
    }

    [Fact]
    public async Task Legacy_plan_can_be_assigned_and_replaced_and_invalid_edits_preserve_it()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Regular);
        var unit = AddUnit(factory, project);
        Assert.Empty((await GetAsync(client, unit.Id, project.Id)).PaymentPlan);

        using var first = await WriteAsync(factory, client, HttpMethod.Put, PlanRoute(unit.Id),
            new { paymentPlan = new[] { Installment(1, 40, 0, "Deposit"), Installment(2, 60, 6) } }, "SuperAdminOnly");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var retainedId = factory.Database.UnitPaymentInstallments.Single(row => row.InstallmentNumber == 1).Id;
        Assert.Equal(["Deposit", "Installment"], (await GetAsync(client, unit.Id, project.Id)).PaymentPlan.Select(row => row.InstallmentName));

        using var replacement = await WriteAsync(factory, client, HttpMethod.Put, PlanRoute(unit.Id),
            new { paymentPlan = new[] { Installment(1, 60, 0, "Downpayment"), Installment(3, 40, 6) } });
        Assert.Equal(HttpStatusCode.OK, replacement.StatusCode);
        Assert.Equal(retainedId, factory.Database.UnitPaymentInstallments.Single(row => row.InstallmentNumber == 1).Id);

        foreach (var plan in new UnitPaymentInstallmentInput?[]?[]
        {
            null, [], [null], [Installment(1, 100, null)], [Installment(1, 100, -1)],
            [Installment(1, 100, 0, " ")], [Installment(1, 100, 0, "Balance")],
            [Installment(1, 39.99999m, 0), Installment(2, 60.00001m, 3)],
            [Installment(1, 50, 0), Installment(1, 50, 3)], [Installment(1, 99, 0)]
        })
        {
            using var invalid = await WriteAsync(factory, client, HttpMethod.Put, PlanRoute(unit.Id), new { paymentPlan = plan });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        var saved = (await GetAsync(client, unit.Id, project.Id)).PaymentPlan;
        Assert.Equal([1, 3], saved.Select(row => row.InstallmentNumber));
        Assert.Equal(["Downpayment", "Installment"], saved.Select(row => row.InstallmentName));
        Assert.Equal([60m, 40m], saved.Select(row => row.InstallmentPercentage));
    }

    [Fact]
    public async Task Unsupported_payment_names_are_rejected_on_create()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Regular);
        using var response = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(project),
            new { number = "U1", size = 10, meterPrice = 100, paymentPlan = new[] { Installment(1, 100, 0, "Balance") } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Installment name must be Downpayment, Installment, or Deposit.", await response.Content.ReadAsStringAsync());
        Assert.Empty(factory.Database.BaseUnits);
        Assert.Empty(factory.Database.UnitPaymentInstallments);
    }

    [Fact]
    public async Task Regular_creation_requires_a_plan_and_initiative_routes_reject_plans()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var regular = AddProject(factory, ProjectType.Regular);
        var initiative = AddProject(factory, ProjectType.Initiative);
        using var missing = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(regular),
            new { number = "U1", size = 10, meterPrice = 100 });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var plan = new[] { Installment(1, 100, 0) };
        const string pricingDate = "2026-11-25T14:30:00+02:00";
        using var initiativeCreate = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(initiative),
            new { number = "U1", size = 10, meterPrice = 100, neighborMeterPrice = 110, pricingDate, paymentPlan = plan });
        Assert.Equal(HttpStatusCode.BadRequest, initiativeCreate.StatusCode);

        using var allowed = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(initiative),
            new { number = "U1", size = 10, meterPrice = 100, neighborMeterPrice = 110, pricingDate, paymentPlan = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
        var unit = Assert.Single(factory.Database.BaseUnits);
        Assert.Empty((await GetAsync(client, unit.Id, initiative.Id)).PaymentPlan);

        using var initiativeEdit = await WriteAsync(factory, client, HttpMethod.Put, PlanRoute(unit.Id), new { paymentPlan = plan });
        Assert.Equal(HttpStatusCode.BadRequest, initiativeEdit.StatusCode);
        Assert.Empty(factory.Database.UnitPaymentInstallments);

        using var missingUnit = await WriteAsync(factory, client, HttpMethod.Put, PlanRoute(Guid.NewGuid()), new { paymentPlan = plan });
        Assert.Equal(HttpStatusCode.NotFound, missingUnit.StatusCode);
    }

    private static UnitPaymentInstallmentInput Installment(int number, decimal percentage, int? months, string name = "Installment") =>
        new()
        {
            InstallmentName = name,
            InstallmentNumber = number,
            InstallmentPercentage = percentage,
            InstallmentPeriodMonths = months
        };

    private static BaseProject AddProject(Part8ApiFactory factory, ProjectType type)
    {
        var project = new BaseProject { Id = Guid.NewGuid(), ProjectType = type, Price = 10_000 };
        factory.Database.BaseProjects.Add(project);
        return project;
    }

    private static BaseUnit AddUnit(Part8ApiFactory factory, BaseProject project)
    {
        var unit = new BaseUnit { Id = Guid.NewGuid(), ProjectId = project.Id };
        factory.Database.BaseUnits.Add(unit);
        return unit;
    }

    private static async Task<Guid> CreateAsync(Part8ApiFactory factory, HttpClient client, BaseProject project,
        string number, UnitPaymentInstallmentInput[] plan)
    {
        using var response = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(project),
            new { number, size = 10, meterPrice = 100, paymentPlan = plan });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<Guid>>())!.Data;
    }

    private sealed record RegularUnitDetail(UnitPaymentInstallmentDto[] PaymentPlan);

    private static async Task<RegularUnitDetail> GetAsync(HttpClient client, Guid unitId, Guid projectId) =>
        (await client.GetFromJsonAsync<ApiResponse<RegularUnitDetail>>(DetailRoute(unitId, projectId)))!.Data;

    [Fact]
    public async Task Initiative_payment_plan_reads_current_prices_in_stage_order()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Initiative);
        var unit = AddUnit(factory, project);
        unit.InitiativeUnit = new InitiativeUnit { UnitId = unit.Id, Percentage = 10m };
        var route = DetailRoute(unit.Id, project.Id);
        Assert.Empty((await ReadDataAsync(client, route)).GetProperty("paymentPlan").EnumerateArray());

        const string date = "2038-06-05T10:00:00+03:00";
        using var create = await WriteAsync(factory, client, HttpMethod.Post, $"/api/v1/admin/projects/{project.Id}/time-plan",
            new { input = new { name = "Schedule", deliveryDate = date }, stages = new[] { new { name = "Foundations", deliveryDate = date, price = 100_000m, pricingDate = date } } });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var plan = Assert.Single(factory.Database.TimePlans);
        var foundations = Assert.Single(plan.TimePlanStages);
        // The HTTP test double does not track child entities or fix up relationships.
        factory.Database.TimePlanStages.Add(foundations);
        var stagesRoute = $"/api/v1/admin/time-plans/{plan.Id}/stages";

        using var add = await WriteAsync(factory, client, HttpMethod.Post, stagesRoute,
            new { name = "Finishing", deliveryDate = date, price = 12.3455m, pricingDate = date });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var finishing = factory.Database.TimePlanStages.Single(stage => stage.Name == "Finishing");
        Assert.Equal(12.3455m, finishing.Price);
        Assert.Equal(DateTimeOffset.Parse(date), finishing.PricingDate);
        plan.TimePlanStages.Add(finishing);
        finishing.SortOrder = 1;
        foundations.SortOrder = 2;

        var template = new StageTemplate { Id = Guid.NewGuid(), Name = "Copied stage", IsActive = true };
        factory.Database.StageTemplates.Add(template);
        using var copy = await WriteAsync(factory, client, HttpMethod.Post, $"{stagesRoute}/from-template",
            new { stageTemplateId = template.Id, deliveryDate = date });
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        var copied = factory.Database.TimePlanStages.Single(stage => stage.Name == template.Name);
        Assert.Equal(0m, copied.Price);
        Assert.Equal(default, copied.PricingDate);
        plan.TimePlanStages.Add(copied);

        var rows = (await ReadDataAsync(client, route)).GetProperty("paymentPlan").EnumerateArray().ToArray();
        Assert.Equal([finishing.Id, foundations.Id, copied.Id], rows.Select(row => row.GetProperty("stageId").GetGuid()));
        Assert.Equal(["Finishing", "Foundations", "Copied stage"], rows.Select(row => row.GetProperty("stageName").GetString()));
        Assert.All(rows, row =>
        {
            Assert.Equal(4, row.EnumerateObject().Count());
            Assert.Equal(10m, row.GetProperty("unitPercentage").GetDecimal());
        });
        Assert.Equal(1.2346m, rows[0].GetProperty("stageCost").GetDecimal());
        Assert.Equal(10_000m, rows[1].GetProperty("stageCost").GetDecimal());
        Assert.Equal(JsonValueKind.Null, rows[2].GetProperty("stageCost").ValueKind);

        var scheduleRoute = $"/api/v1/projects/{project.Id}/time-plan";
        var stages = (await ReadDataAsync(client, scheduleRoute)).GetProperty("stages");
        Assert.Equal(100_000m, stages[1].GetProperty("price").GetDecimal());
        Assert.Equal(DateTimeOffset.Parse(date), stages[0].GetProperty("pricingDate").GetDateTimeOffset());
        Assert.Equal(0m, stages[2].GetProperty("price").GetDecimal());
        Assert.Equal(JsonValueKind.Null, stages[2].GetProperty("pricingDate").ValueKind);

        using var zero = await WriteAsync(factory, client, HttpMethod.Patch, $"{stagesRoute}/{copied.Id}",
            new { name = copied.Name, deliveryDate = date, price = 0m, pricingDate = date });
        Assert.Equal(HttpStatusCode.OK, zero.StatusCode);
        using var rename = await WriteAsync(factory, client, HttpMethod.Patch, $"{stagesRoute}/{copied.Id}",
            new { name = "Renamed", deliveryDate = date });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        var updated = (await ReadDataAsync(client, route)).GetProperty("paymentPlan")[2];
        Assert.Equal("Renamed", updated.GetProperty("stageName").GetString());
        Assert.Equal(0m, updated.GetProperty("stageCost").GetDecimal());
        var prefill = (await ReadDataAsync(client, scheduleRoute)).GetProperty("stages")[2];
        Assert.Equal(0m, prefill.GetProperty("price").GetDecimal());
        Assert.Equal(DateTimeOffset.Parse(date), prefill.GetProperty("pricingDate").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("\"price\": 1")]
    [InlineData("\"pricingDate\": \"2038-06-05T10:00:00Z\"")]
    [InlineData("\"price\": null")]
    [InlineData("\"price\": -1, \"pricingDate\": \"2038-06-05T10:00:00Z\"")]
    [InlineData("\"price\": 1.23456, \"pricingDate\": \"2038-06-05T10:00:00Z\"")]
    [InlineData("\"price\": 1000000000000000, \"pricingDate\": \"2038-06-05T10:00:00Z\"")]
    [InlineData("\"price\": \"100\", \"pricingDate\": \"2038-06-05T10:00:00Z\"")]
    [InlineData("\"price\": 100, \"pricingDate\": \"2038-06-05T10:00:00\"")]
    [InlineData("\"price\": 100, \"pricingDate\": \"2038-06-05\"")]
    public async Task Invalid_stage_prices_are_rejected_for_add_edit_and_initial_creation(string pricing)
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Initiative);
        var plan = new TimePlan { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid() };
        factory.Database.TimePlans.Add(plan);
        var stage = new TimePlanStage { Id = Guid.NewGuid(), TimePlanId = plan.Id, Name = "Saved stage", Price = 123m };
        factory.Database.TimePlanStages.Add(stage);
        var route = $"/api/v1/admin/time-plans/{plan.Id}/stages";
        using var body = JsonDocument.Parse($$"""{"name":"Stage","deliveryDate":"2039-01-01T00:00:00Z",{{pricing}}}""");

        using var add = await WriteAsync(factory, client, HttpMethod.Post, route, body.RootElement);
        using var edit = await WriteAsync(factory, client, HttpMethod.Patch, $"{route}/{stage.Id}", body.RootElement);
        using var create = await WriteAsync(factory, client, HttpMethod.Post, $"/api/v1/admin/projects/{project.Id}/time-plan",
            new { input = new { name = "Schedule", deliveryDate = "2039-01-01T00:00:00Z" }, stages = new[] { body.RootElement } });
        Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Single(factory.Database.TimePlans);
        Assert.Single(factory.Database.TimePlanStages);
        Assert.Equal(123m, stage.Price);
        Assert.Equal("Saved stage", stage.Name);
    }

    private static async Task<JsonElement> ReadDataAsync(HttpClient client, string route) =>
        (await client.GetFromJsonAsync<JsonElement>(route)).GetProperty("data");

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public async Task Manual_stage_status_is_saved_on_both_creation_routes(int? status, int expected)
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Initiative);
        const string date = "2038-06-05T10:00:00Z";
        var draft = new Dictionary<string, object>
        {
            ["name"] = "Stage",
            ["deliveryDate"] = date,
            ["price"] = 0m,
            ["pricingDate"] = date
        };
        if (status.HasValue)
            draft["status"] = status.Value;

        using var create = await WriteAsync(factory, client, HttpMethod.Post, $"/api/v1/admin/projects/{project.Id}/time-plan",
            new { input = new { name = "Schedule", deliveryDate = date }, stages = new[] { draft } });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var plan = Assert.Single(factory.Database.TimePlans);
        var read = await ReadDataAsync(client, $"/api/v1/projects/{project.Id}/time-plan");
        Assert.Equal(expected, read.GetProperty("stages")[0].GetProperty("status").GetInt32());

        using var add = await WriteAsync(factory, client, HttpMethod.Post, $"/api/v1/admin/time-plans/{plan.Id}/stages", draft);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var added = Assert.Single(factory.Database.TimePlanStages);
        Assert.Equal((TimePlanStageStatus)expected, added.Status);
        Assert.Equal(0m, added.Price);
    }

    [Fact]
    public async Task Copied_stage_can_move_between_statuses_without_pricing_or_updating_items()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var plan = new TimePlan { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid() };
        factory.Database.TimePlans.Add(plan);
        var template = new StageTemplate { Id = Guid.NewGuid(), Name = "Copied stage", IsActive = true };
        var itemTemplate = new ItemTemplate { Id = Guid.NewGuid(), Name = "Copied item", IsActive = true };
        factory.Database.StageTemplates.Add(template);
        factory.Database.StageTemplateItems.Add(new StageTemplateItem
        {
            StageTemplateId = template.Id, ItemTemplateId = itemTemplate.Id, ItemTemplate = itemTemplate, SortOrder = 1
        });
        const string date = "2038-06-05T10:00:00Z";
        var stagesRoute = $"/api/v1/admin/time-plans/{plan.Id}/stages";
        using var copy = await WriteAsync(factory, client, HttpMethod.Post, $"{stagesRoute}/from-template",
            new { stageTemplateId = template.Id, deliveryDate = date, items = new[] { new { itemTemplateId = itemTemplate.Id, dueDate = date } } });
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        var stage = Assert.Single(factory.Database.TimePlanStages);
        Assert.Equal(TimePlanStageStatus.Pending, stage.Status);
        var item = Assert.Single(stage.PlanStageItems);
        var stageRoute = $"{stagesRoute}/{stage.Id}";

        foreach (var status in new[] { 1, 2, 0 })
        {
            using var edit = await WriteAsync(factory, client, HttpMethod.Patch, stageRoute,
                new { name = stage.Name, deliveryDate = date, status });
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            Assert.Equal((TimePlanStageStatus)status, stage.Status);
        }

        using var complete = await WriteAsync(factory, client, HttpMethod.Patch, stageRoute,
            new { name = stage.Name, deliveryDate = date, status = 2 });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        using var rename = await WriteAsync(factory, client, HttpMethod.Patch, stageRoute,
            new { name = "Renamed", deliveryDate = date });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal(TimePlanStageStatus.Completed, stage.Status);
        Assert.Equal(default, stage.PricingDate);
        Assert.Equal(PlanStageItemStatus.Pending, item.Status);
    }

    [Fact]
    public async Task Invalid_status_and_absent_manual_pricing_are_rejected()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var project = AddProject(factory, ProjectType.Initiative);
        var plan = new TimePlan { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid() };
        factory.Database.TimePlans.Add(plan);
        var stage = new TimePlanStage { Id = Guid.NewGuid(), TimePlanId = plan.Id, Status = TimePlanStageStatus.Processing };
        factory.Database.TimePlanStages.Add(stage);
        const string date = "2038-06-05T10:00:00Z";
        var route = $"/api/v1/admin/time-plans/{plan.Id}/stages";
        var invalid = new { name = "Stage", deliveryDate = date, price = 0m, pricingDate = date, status = 3 };
        var missingPricing = new { name = "Stage", deliveryDate = date, status = 2 };
        foreach (var draft in new object[] { invalid, missingPricing })
        {
            using var add = await WriteAsync(factory, client, HttpMethod.Post, route, draft);
            using var create = await WriteAsync(factory, client, HttpMethod.Post, $"/api/v1/admin/projects/{project.Id}/time-plan",
                new { input = new { name = "Schedule", deliveryDate = date }, stages = new[] { draft } });
            Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        }

        using var edit = await WriteAsync(factory, client, HttpMethod.Patch, $"{route}/{stage.Id}",
            new { name = "Stage", deliveryDate = date, status = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        Assert.Equal(TimePlanStageStatus.Processing, stage.Status);
        Assert.Single(factory.Database.TimePlans);
        Assert.Single(factory.Database.TimePlanStages);
    }

    private static async Task<HttpResponseMessage> WriteAsync(Part8ApiFactory factory, HttpClient client,
        HttpMethod method, string route, object body, string actor = "AdminOnly")
    {
        using var request = new HttpRequestMessage(method, route) { Content = JsonContent.Create(body) };
        await HttpTestRequests.AddProofAsync(client, request, factory.Credential(actor));
        return await client.SendAsync(request);
    }

    private static string CreateRoute(BaseProject project) => $"/api/v1/admin/projects/{project.Id}/units";
    private static string PlanRoute(Guid unitId) => $"/api/v1/admin/units/{unitId}/payment-plan";
    private static string DetailRoute(Guid unitId, Guid projectId) => $"/api/v1/units/{unitId}?projectId={projectId}";
}
