namespace Brouj.Application.Features.Projects.DTOs;

public sealed class PaymentPlanDto
{
    public decimal DownpaymentStartFrom { get; init; }
    public decimal InstallmentStartFrom { get; init; }
    public int RepaymentPeriod { get; init; }
}
