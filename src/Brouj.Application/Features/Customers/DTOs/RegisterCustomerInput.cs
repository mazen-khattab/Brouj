using System.Text.Json.Serialization;

namespace Brouj.Application.Features.Customers.DTOs;

/// <summary>Explicit Register Customer Input contract; excludes persistence and credential secrets.</summary>
public sealed class RegisterCustomerInput
{
    public string FName { get; init; } = string.Empty;

    public string LName { get; init; } = string.Empty;

    public string Phone { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdentityNumber { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? RegularReservationUnitId { get; init; }

    public string Email { get; init; } = string.Empty;

    public string Password { get; init; } = string.Empty;
}
