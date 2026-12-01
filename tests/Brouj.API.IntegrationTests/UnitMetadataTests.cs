using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Brouj.API.IntegrationTests.Support;
using Brouj.Application.Common.Models;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;

namespace Brouj.API.IntegrationTests;

public sealed class UnitMetadataTests
{
    private const string OriginalDate = "2026-11-25T14:30:00+02:00";
    private const string CorrectedDate = "2026-11-24T10:00:00Z";
    private const string RepricingDate = "2026-11-26T11:00:00+02:00";

    [Fact]
    public async Task Regular_unit_fields_round_trip_and_support_clearing_and_omission()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var projectId = AddProject(factory, ProjectType.Regular);
        using var created = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(projectId), new
        {
            number = "U1", size = 10, meterPrice = 100, trend = "  North  ", excellencePercentage = 100,
            paymentPlan = new[] { new { installmentName = "Deposit", installmentNumber = 1, installmentPercentage = 100, installmentPeriodMonths = 0 } }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var unitId = (await created.Content.ReadFromJsonAsync<ApiResponse<Guid>>())!.Data;
        await AssertReadBackAsync(client, unitId, projectId, "North", 100, null);

        var route = UpdateRoute(unitId, projectId);
        using var omitted = await WriteAsync(factory, client, HttpMethod.Patch, route,
            new { number = "U2", size = 10, meterPrice = 100 });
        Assert.Equal(HttpStatusCode.OK, omitted.StatusCode);
        await AssertReadBackAsync(client, unitId, projectId, "North", 100, null);

        using var cleared = await WriteAsync(factory, client, HttpMethod.Patch, route,
            new { number = "U2", size = 10, meterPrice = 100, trend = "", excellencePercentage = 0 });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        await AssertReadBackAsync(client, unitId, projectId, "", 0, null);

        using var rejected = await WriteAsync(factory, client, HttpMethod.Patch, route,
            new { number = "U3", size = 10, meterPrice = 100, pricingDate = OriginalDate });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal("U2", factory.Database.BaseUnits.Single().Number);
        Assert.Equal(3, factory.Database.SaveCount);

        // A leftover initiative row must not expose a pricing date for a regular unit.
        factory.Database.BaseUnits.Single().InitiativeUnit = new InitiativeUnit { PricingDate = DateTimeOffset.Parse(OriginalDate) };
        await AssertReadBackAsync(client, unitId, projectId, "", 0, null);
    }

    [Fact]
    public async Task Initiative_requires_a_date_on_create_and_repricing_and_accepts_date_corrections()
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var projectId = AddProject(factory, ProjectType.Initiative);
        var basicInput = new { number = "U1", size = 10, meterPrice = 100, neighborMeterPrice = 150 };
        using var missing = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(projectId), basicInput);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Empty(factory.Database.BaseUnits);
        Assert.Empty(factory.Database.InitiativeUnits);

        using var created = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(projectId),
            new { number = "U1", size = 10, meterPrice = 100, neighborMeterPrice = 150, pricingDate = OriginalDate, excellencePercentage = 12.35m });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var unit = Assert.Single(factory.Database.BaseUnits);
        var initiative = Assert.Single(factory.Database.InitiativeUnits);
        // Mirror the relationship fixup provided by EF in production.
        unit.InitiativeUnit = initiative;
        await AssertReadBackAsync(client, unit.Id, projectId, "", 12.35, DateTimeOffset.Parse(OriginalDate));

        var route = UpdateRoute(unit.Id, projectId);
        using var omitted = await WriteAsync(factory, client, HttpMethod.Patch, route, basicInput);
        Assert.Equal(HttpStatusCode.OK, omitted.StatusCode);
        Assert.Equal(DateTimeOffset.Parse(OriginalDate), initiative.PricingDate);

        using var corrected = await WriteAsync(factory, client, HttpMethod.Patch, route,
            new { number = "U1", size = 10, meterPrice = 100, neighborMeterPrice = 150, pricingDate = CorrectedDate, trend = "East" });
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        await AssertReadBackAsync(client, unit.Id, projectId, "East", 12.35, DateTimeOffset.Parse(CorrectedDate));

        using var rejected = await WriteAsync(factory, client, HttpMethod.Patch, route,
            new { number = "U2", size = 10, meterPrice = 120, neighborMeterPrice = 160, trend = "West" });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(100, unit.MeterPrice);
        Assert.Equal("East", unit.Trend);
        Assert.Equal(DateTimeOffset.Parse(CorrectedDate), initiative.PricingDate);
        Assert.Equal(3, factory.Database.SaveCount);

        using var repriced = await WriteAsync(factory, client, HttpMethod.Patch, route,
            new { number = "U1", size = 10, meterPrice = 120, neighborMeterPrice = 160, pricingDate = RepricingDate });
        Assert.Equal(HttpStatusCode.OK, repriced.StatusCode);
        Assert.Equal(120, unit.MeterPrice);
        Assert.Equal(160, initiative.NeighborMeterPrice);
        Assert.Equal(12, initiative.Percentage);
        await AssertReadBackAsync(client, unit.Id, projectId, "East", 12.35, DateTimeOffset.Parse(RepricingDate));
    }

    [Theory]
    [InlineData("excellencePercentage", -0.01)]
    [InlineData("excellencePercentage", 100.01)]
    [InlineData("excellencePercentage", 12.345)]
    [InlineData("excellencePercentage", "12.34")]
    [InlineData("trend", "1234567890123456789012345678901234567890123456789012345678901234567")]
    [InlineData("pricingDate", "not a date")]
    [InlineData("pricingDate", OriginalDate)]
    public async Task Invalid_regular_unit_metadata_is_rejected_on_create(string field, object value)
    {
        using var factory = new Part8ApiFactory(false);
        using var client = factory.CreateHttpsClient();
        var projectId = AddProject(factory, ProjectType.Regular);
        var body = new Dictionary<string, object>
        {
            ["number"] = "U1", ["size"] = 10, ["meterPrice"] = 100,
            ["paymentPlan"] = new[] { new { installmentName = "Deposit", installmentNumber = 1, installmentPercentage = 100, installmentPeriodMonths = 0 } },
            [field] = value
        };

        using var response = await WriteAsync(factory, client, HttpMethod.Post, CreateRoute(projectId), body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(factory.Database.BaseUnits);
        Assert.Empty(factory.Database.UnitPaymentInstallments);
        Assert.Equal(0, factory.Database.SaveCount);
    }

    private static async Task AssertReadBackAsync(HttpClient client, Guid unitId, Guid projectId,
        string trend, double percentage, DateTimeOffset? date)
    {
        var detail = await client.GetFromJsonAsync<ApiResponse<JsonElement>>($"/api/v1/units/{unitId}?projectId={projectId}");
        var list = await client.GetFromJsonAsync<ApiResponse<JsonElement>>($"/api/v1/projects/{projectId}/units");

        foreach (var data in new[] { detail!.Data, Assert.Single(list!.Data.GetProperty("items").EnumerateArray()) })
        {
            Assert.Equal(trend, data.GetProperty("trend").GetString());
            Assert.Equal(percentage, data.GetProperty("excellencePercentage").GetDouble());
            var pricingDate = data.GetProperty("pricingDate");
            Assert.Equal(date, pricingDate.ValueKind == JsonValueKind.Null ? null : pricingDate.GetDateTimeOffset());
        }
    }

    private static Guid AddProject(Part8ApiFactory factory, ProjectType type)
    {
        var project = new BaseProject { Id = Guid.NewGuid(), ProjectType = type, Price = 10_000 };
        factory.Database.BaseProjects.Add(project);
        return project.Id;
    }

    private static async Task<HttpResponseMessage> WriteAsync(Part8ApiFactory factory, HttpClient client,
        HttpMethod method, string route, object body)
    {
        using var request = new HttpRequestMessage(method, route) { Content = JsonContent.Create(body) };
        await HttpTestRequests.AddProofAsync(client, request, factory.Credential("AdminOnly"));
        return await client.SendAsync(request);
    }

    private static string CreateRoute(Guid projectId) => $"/api/v1/admin/projects/{projectId}/units";
    private static string UpdateRoute(Guid unitId, Guid projectId) => $"/api/v1/admin/units/{unitId}?projectId={projectId}";
}
