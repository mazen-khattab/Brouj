using System.Text.Json.Serialization;

namespace Brouj.Application.Features.Units.DTOs;

[JsonDerivedType(typeof(UnitPaymentInstallmentDto))]
[JsonDerivedType(typeof(InitiativeStagePaymentDto))]
public abstract class UnitPaymentPlanRowDto
{
}
