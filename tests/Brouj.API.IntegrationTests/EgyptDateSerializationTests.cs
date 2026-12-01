using System.Text.Json;
using Brouj.API.IntegrationTests.Support;
using Brouj.Application.Features.TimePlans.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Brouj.API.IntegrationTests;

public sealed class EgyptDateSerializationTests
{
    [Fact]
    public async Task Responses_use_Egypt_offsets_including_nullable_nested_values_and_day_rollover()
    {
        await using var factory = new Part8ApiFactory();
        using var client = factory.CreateHttpsClient();
        using var response = await client.GetAsync("/__tests/transport/dates");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;

        Assert.Equal("2026-01-16T01:30:00+02:00", root.GetProperty("winter").GetString());
        Assert.Equal("2026-07-16T02:30:00+03:00", root.GetProperty("summer").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("missing").ValueKind);
        Assert.Equal("2026-01-16T06:30:00+02:00", root.GetProperty("nested")[0].GetProperty("date").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-07-15T23:30:00Z"), root.GetProperty("summer").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("2026-01-15T23:30:00Z", "2026-01-16T01:30:00+02:00")]
    [InlineData("2026-07-15T23:30:00Z", "2026-07-16T02:30:00+03:00")]
    [InlineData("2026-01-16T01:30:00+02:00", "2026-01-16T01:30:00+02:00")]
    public void Stage_pricing_converter_uses_the_API_timezone_when_writing(string input, string expected)
    {
        using var factory = new Part8ApiFactory();
        var options = factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        var date = DateTimeOffset.Parse(input);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new StageUpdateInput { PricingDate = date }, options));

        Assert.Equal(expected, json.RootElement.GetProperty("pricingDate").GetString());
    }

    [Fact]
    public void Reading_retains_the_request_offset_and_nullable_values()
    {
        using var factory = new Part8ApiFactory();
        var options = factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        var date = JsonSerializer.Deserialize<DateTimeOffset>("\"2026-07-15T23:30:00-05:00\"", options);
        var stage = JsonSerializer.Deserialize<StageUpdateInput>("{\"pricingDate\":\"2026-07-15T23:30:00-05:00\"}", options)!;

        Assert.Equal(TimeSpan.FromHours(-5), date.Offset);
        Assert.Equal(TimeSpan.FromHours(-5), stage.PricingDate!.Value.Offset);
        Assert.Null(JsonSerializer.Deserialize<DateTimeOffset?>("null", options));
    }
}
