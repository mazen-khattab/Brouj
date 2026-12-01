using Brouj.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Brouj.API.IntegrationTests.Support;

[ApiController]
[Route("__tests/transport")]
public sealed class TransportProbeController : ControllerBase
{
    [HttpGet("connection")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitCategories.PublicReads)]
    public IActionResult GetConnection() => Ok(new
    {
        Scheme = Request.Scheme,
        Address = HttpContext.Connection.RemoteIpAddress?.ToString()
    });

    [HttpGet("dates")]
    [AllowAnonymous]
    public IActionResult GetDates() => Ok(new
    {
        Winter = DateTimeOffset.Parse("2026-01-15T23:30:00Z"),
        Summer = DateTimeOffset.Parse("2026-07-15T23:30:00Z"),
        Missing = (DateTimeOffset?)null,
        Nested = new[] { new { Date = (DateTimeOffset?)DateTimeOffset.Parse("2026-01-15T23:30:00-05:00") } }
    });
}
