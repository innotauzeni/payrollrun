using MediatR;
using Payroll.Application.Abstractions;

namespace Payroll.Application.Features;

/// <summary>Changing the email or username needs the current password.</summary>
public sealed record UpdateProfileRequest(string Name, string Surname, string Email, string UserName, string? Phone, string? CurrentPassword);

public enum RecordKind { Branch, Department, CostCentre, Grade, JobTitle, LabourBody, Bank, PayGroup, Currency, TransactionCode, Employee, Company }

public interface IDeletionService
{
    /// <summary>Removes a record nothing depends on; anything in use is refused.</summary>
    Task DeleteAsync(RecordKind kind, Guid id, CancellationToken ct);
}

public record UpdateProfileCommand(string UserId, UpdateProfileRequest Body) : IRequest<AuthResult>;
public record DeleteRecordCommand(RecordKind Kind, Guid Id) : IRequest<Unit>;
public record DeleteUserCommand(string Id) : IRequest<Unit>;

public sealed class AccountHandlers :
    IRequestHandler<UpdateProfileCommand, AuthResult>,
    IRequestHandler<DeleteRecordCommand, Unit>,
    IRequestHandler<DeleteUserCommand, Unit>
{
    private readonly IAuthService _auth;
    private readonly IDeletionService _deletion;
    private readonly IUserService _users;
    public AccountHandlers(IAuthService auth, IDeletionService deletion, IUserService users) { _auth = auth; _deletion = deletion; _users = users; }

    public Task<AuthResult> Handle(UpdateProfileCommand r, CancellationToken ct) => _auth.UpdateProfileAsync(r.UserId, r.Body, ct);
    public async Task<Unit> Handle(DeleteRecordCommand r, CancellationToken ct) { await _deletion.DeleteAsync(r.Kind, r.Id, ct); return Unit.Value; }
    public async Task<Unit> Handle(DeleteUserCommand r, CancellationToken ct) { await _users.DeleteAsync(r.Id, ct); return Unit.Value; }
}
