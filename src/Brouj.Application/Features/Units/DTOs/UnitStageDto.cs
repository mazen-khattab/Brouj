namespace Brouj.Application.Features.Units.DTOs;

public sealed class UnitStageDto
{
    public string StageName { get; init; } = string.Empty;

    public decimal StagePrice { get; init; }

    public bool IsCompleted { get; set; } = false;
}
