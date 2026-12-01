using Brouj.Domain.Enums;

namespace Brouj.Domain.Extensions;

public static class InstallmentTypeExtensions
{
    public static string ToDatabaseString(this InstallmentType value) => value switch
    {
        InstallmentType.Downpayment => nameof(InstallmentType.Downpayment),
        InstallmentType.Installment => nameof(InstallmentType.Installment),
        InstallmentType.Deposit => nameof(InstallmentType.Deposit),
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown installment type.")
    };

    public static InstallmentType ToInstallmenType(this string value) => value switch
    {
        nameof(InstallmentType.Downpayment) => InstallmentType.Downpayment,
        nameof(InstallmentType.Installment) => InstallmentType.Installment,
        nameof(InstallmentType.Deposit) => InstallmentType.Deposit,
        _ => throw new ArgumentException("Unknown installment name.", nameof(value))
    };
}
