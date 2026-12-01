namespace Brouj.Application.Features.Units.DTOs;

public sealed class InitiativeStagePaymentDto : UnitPaymentPlanRowDto
{
    public Guid StageId { get; init; }
    public string StageName { get; init; } = string.Empty;
    public decimal UnitPercentage { get; init; }
    public decimal? StageCost { get; init; }
}
