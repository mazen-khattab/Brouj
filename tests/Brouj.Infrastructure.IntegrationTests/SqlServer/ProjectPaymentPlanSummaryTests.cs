using System.Data.Common;
using Brouj.Application.Features.Projects.DTOs;
using Brouj.Application.Features.Projects.Queries.GetById;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Brouj.Infrastructure.IntegrationTests.SqlServer;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class ProjectPaymentPlanSummaryTests(SqlServerFixture fixture)
{
    [SqlServerFact]
    public async Task Project_detail_aggregates_amounts_and_periods_in_one_projection()
    {
        await using var database = await fixture.CreateDatabaseAsync(applyMigrations: true);
        await using var seed = database.CreateContext();
        var graph = await TestGraph.SeedAsync(seed, reservations: false);
        graph.Unit.Size = 50.0014m;
        var otherProject = new BaseProject { Area = graph.Area, Name = "Other project", Size = 1, Price = 1, ProjectType = ProjectType.Regular };
        var cheaperUnit = new BaseUnit { Project = otherProject, Number = "U1", MeterPrice = 1, Size = 1 };
        seed.UnitPaymentInstallments.AddRange(
            Payment(graph.Unit, 1, InstallmentType.Downpayment, 10.0001m, 0),
            Payment(graph.Unit, 2, InstallmentType.Installment, 88.9999m, 24),
            Payment(graph.Unit, 3, InstallmentType.Deposit, 1, 120),
            Payment(graph.OtherUnit, 1, InstallmentType.Downpayment, 80, 0),
            Payment(graph.OtherUnit, 2, InstallmentType.Installment, 20, 36),
            Payment(cheaperUnit, 1, InstallmentType.Downpayment, 10, 0),
            Payment(cheaperUnit, 2, InstallmentType.Installment, 90, 240));
        await seed.SaveChangesAsync();

        var capture = new ReadCommands();
        await using var reader = database.CreateContext(interceptors: [capture]);
        var handler = new GetProjectByIdQueryHandler(reader);
        var result = await handler.Handle(new GetProjectByIdQuery { Id = graph.Project.Id }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var plan = Assert.IsType<PaymentPlanDto>(result.Value.PaymentPlanDto);
        Assert.Equal(50.00250002m, plan.DownpaymentStartFrom);
        Assert.Equal(120m, plan.InstallmentStartFrom);
        Assert.Equal(120, plan.RepaymentPeriod);
        Assert.Equal(3, capture.Commands.Count);
        Assert.Contains("MIN(", capture.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MAX(", capture.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[UnitPaymentInstallments]", capture.Commands[0]);
    }

    [SqlServerFact]
    public async Task Summary_is_null_when_a_payment_type_is_missing_or_the_project_is_an_initiative()
    {
        await using var database = await fixture.CreateDatabaseAsync(applyMigrations: true);
        await using var context = database.CreateContext();
        var graph = await TestGraph.SeedAsync(context, reservations: false);
        var handler = new GetProjectByIdQueryHandler(context);
        var query = new GetProjectByIdQuery { Id = graph.Project.Id };

        Assert.Null((await handler.Handle(query, CancellationToken.None)).Value.PaymentPlanDto);

        var payment = Payment(graph.Unit, 1, InstallmentType.Downpayment, 100, 0);
        context.UnitPaymentInstallments.Add(payment);
        await context.SaveChangesAsync();
        Assert.Null((await handler.Handle(query, CancellationToken.None)).Value.PaymentPlanDto);

        payment.InstallmentName = InstallmentType.Installment;
        await context.SaveChangesAsync();
        Assert.Null((await handler.Handle(query, CancellationToken.None)).Value.PaymentPlanDto);

        payment.InstallmentPercentage = 50;
        context.UnitPaymentInstallments.Add(Payment(graph.Unit, 2, InstallmentType.Downpayment, 50, 0));
        graph.Unit.MeterPrice = 0;
        await context.SaveChangesAsync();
        var plan = Assert.IsType<PaymentPlanDto>((await handler.Handle(query, CancellationToken.None)).Value.PaymentPlanDto);
        Assert.Equal(0m, plan.DownpaymentStartFrom);
        Assert.Equal(0m, plan.InstallmentStartFrom);

        graph.Project.ProjectType = ProjectType.Initiative;
        await context.SaveChangesAsync();
        Assert.Null((await handler.Handle(query, CancellationToken.None)).Value.PaymentPlanDto);
    }

    private static UnitPaymentInstallment Payment(BaseUnit unit, int number, InstallmentType type, decimal percentage, int months) =>
        new()
        {
            Unit = unit,
            InstallmentNumber = number,
            InstallmentName = type,
            InstallmentPercentage = percentage,
            InstallmentPeriodMonths = months
        };

    private sealed class ReadCommands : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
