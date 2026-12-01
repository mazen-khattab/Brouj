using Brouj.Application.Abstractions.Authentication;
using Brouj.Application.Abstractions.Persistence;
using Brouj.Application.Common.DTOs;
using Brouj.Application.Common.Models;
using Brouj.Application.Common.Services;
using Brouj.Application.Common.Utils;
using Brouj.Application.Features.Customers.Errors;
using Brouj.Domain.Entities;
using Brouj.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Brouj.Application.Features.Customers.Commands.Register;

public sealed class RegisterCustomerCommandHandler : IRequestHandler<RegisterCustomerCommand, Result<AuthSessionDto>>
{
    private readonly IApplicationDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IRefreshTokenService _refresh;
    private readonly SessionResponse _response;
    private readonly ILogger<RegisterCustomerCommandHandler> _logger;

    public RegisterCustomerCommandHandler(
        IApplicationDbContext db,
        IPasswordHasher hasher,
        IRefreshTokenService refresh,
        SessionResponse response,
        ILogger<RegisterCustomerCommandHandler> logger)
    {
        _db = db;
        _hasher = hasher;
        _refresh = refresh;
        _response = response;
        _logger = logger;
    }

    public async Task<Result<AuthSessionDto>> Handle(RegisterCustomerCommand request, CancellationToken cancellationToken)
    {
        _logger.LogDebug("Starting customer registration. Regular booking signup: {IsRegularBookingSignup}.",
            request.Input.RegularReservationUnitId.HasValue);

        if (request.Input.RegularReservationUnitId is Guid unitId &&
            !await _db.BaseUnits.AsNoTracking().Where(unit => unit.Id == unitId)
                .Join(_db.BaseProjects, unit => unit.ProjectId, project => project.Id, (_, project) => project.ProjectType)
                .AnyAsync(type => type == ProjectType.Regular, cancellationToken))
        {
            _logger.LogWarning("Customer registration rejected because booking signup requires a regular unit.");
            return Result<AuthSessionDto>.Failure(CustomerErrors.Validation("A regular unit is required for booking signup."));
        }

        var id = Guid.NewGuid();
        var email = InputRules.NormalizeEmail(request.Input.Email);
        var identityNumber = request.Input.IdentityNumber;

        if (await _db.Customers.AsNoTracking().AnyAsync(customer =>
            customer.Id != id && (customer.Email == email || customer.Phone == request.Input.Phone ||
                (identityNumber != null && customer.IdentityNumber == identityNumber)), cancellationToken))
        {
            _logger.LogWarning("Customer registration rejected because account details are already in use.");
            return Result<AuthSessionDto>.Failure(CustomerErrors.Conflict("The supplied account details cannot be used."));
        }

        var entity = new Customer
        {
            Id = id,
            FName = request.Input.FName.Trim(),
            LName = request.Input.LName.Trim(),
            Phone = request.Input.Phone,
            IdentityNumber = identityNumber,
            Email = email,
            HashPassword = _hasher.Hash(request.Input.Password)
        };

        _db.Customers.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        _logger.LogDebug("Customer account saved. Issuing the registration session.");

        // RefreshTokenService uses an isolated context; the account must be committed before issuing its session.
        var credentials = await _refresh.CreateCustomerAsync(id, cancellationToken);

        var result = _response.Write(credentials);
        if (result.IsSuccess)
        {
            _logger.LogInformation("Customer registration completed and a session was issued.");
        }
        else
        {
            _logger.LogWarning("Customer account was saved but a registration session could not be issued.");
        }

        return result;
    }
}
