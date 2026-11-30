using MediatR;
using Payroll.Application.Abstractions;

namespace Payroll.Application.Features;

// One thin handler per use case, delegating to the service that owns the rules.

// ---- sign-in ---------------------------------------------------------------------------------------------------
public record LoginCommand(LoginRequest Body) : IRequest<AuthResult>;
public record RefreshCommand(string RefreshToken) : IRequest<AuthResult>;
public record LogoutCommand(string RefreshToken) : IRequest<Unit>;
public record ChangePasswordCommand(string UserId, ChangePasswordRequest Body) : IRequest<AuthResult>;
public record MeQuery(string UserId) : IRequest<MeDto>;

public sealed class AuthHandlers :
    IRequestHandler<LoginCommand, AuthResult>,
    IRequestHandler<RefreshCommand, AuthResult>,
    IRequestHandler<LogoutCommand, Unit>,
    IRequestHandler<ChangePasswordCommand, AuthResult>,
    IRequestHandler<MeQuery, MeDto>
{
    private readonly IAuthService _s;
    public AuthHandlers(IAuthService s) => _s = s;

    public Task<AuthResult> Handle(LoginCommand r, CancellationToken ct) => _s.LoginAsync(r.Body, ct);
    public Task<AuthResult> Handle(RefreshCommand r, CancellationToken ct) => _s.RefreshAsync(r.RefreshToken, ct);
    public async Task<Unit> Handle(LogoutCommand r, CancellationToken ct) { await _s.LogoutAsync(r.RefreshToken, ct); return Unit.Value; }
    public Task<AuthResult> Handle(ChangePasswordCommand r, CancellationToken ct) => _s.ChangePasswordAsync(r.UserId, r.Body, ct);
    public Task<MeDto> Handle(MeQuery r, CancellationToken ct) => _s.MeAsync(r.UserId, ct);
}

// ---- companies -------------------------------------------------------------------------------------------------
public record ListClientsQuery : IRequest<IReadOnlyList<ClientDto>>;
public record CreateClientCommand(CreateClientRequest Body) : IRequest<ClientDto>;
public record UpdateClientCommand(Guid Id, SaveClientRequest Body) : IRequest<ClientDto>;
public record SetClientActiveCommand(Guid Id, bool Active) : IRequest<ClientDto>;

public sealed class ClientHandlers :
    IRequestHandler<ListClientsQuery, IReadOnlyList<ClientDto>>,
    IRequestHandler<CreateClientCommand, ClientDto>,
    IRequestHandler<UpdateClientCommand, ClientDto>,
    IRequestHandler<SetClientActiveCommand, ClientDto>
{
    private readonly IClientService _s;
    public ClientHandlers(IClientService s) => _s = s;

    public Task<IReadOnlyList<ClientDto>> Handle(ListClientsQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<ClientDto> Handle(CreateClientCommand r, CancellationToken ct) => _s.CreateAsync(r.Body, ct);
    public Task<ClientDto> Handle(UpdateClientCommand r, CancellationToken ct) => _s.UpdateAsync(r.Id, r.Body, ct);
    public Task<ClientDto> Handle(SetClientActiveCommand r, CancellationToken ct) => _s.SetActiveAsync(r.Id, r.Active, ct);
}

// ---- users -----------------------------------------------------------------------------------------------------
public record ListUsersQuery(Guid? ClientId) : IRequest<IReadOnlyList<UserDto>>;
public record AssignableRolesQuery : IRequest<IReadOnlyList<RoleDto>>;
public record CreateUserCommand(CreateUserRequest Body) : IRequest<UserDto>;
public record UpdateUserCommand(string Id, UpdateUserRequest Body) : IRequest<UserDto>;
public record ResetPasswordCommand(string Id, ResetPasswordRequest Body) : IRequest<Unit>;

public sealed class UserHandlers :
    IRequestHandler<ListUsersQuery, IReadOnlyList<UserDto>>,
    IRequestHandler<AssignableRolesQuery, IReadOnlyList<RoleDto>>,
    IRequestHandler<CreateUserCommand, UserDto>,
    IRequestHandler<UpdateUserCommand, UserDto>,
    IRequestHandler<ResetPasswordCommand, Unit>
{
    private readonly IUserService _s;
    public UserHandlers(IUserService s) => _s = s;

    public Task<IReadOnlyList<UserDto>> Handle(ListUsersQuery r, CancellationToken ct) => _s.ListAsync(r.ClientId, ct);
    public Task<IReadOnlyList<RoleDto>> Handle(AssignableRolesQuery r, CancellationToken ct) => _s.AssignableRolesAsync(ct);
    public Task<UserDto> Handle(CreateUserCommand r, CancellationToken ct) => _s.CreateAsync(r.Body, ct);
    public Task<UserDto> Handle(UpdateUserCommand r, CancellationToken ct) => _s.UpdateAsync(r.Id, r.Body, ct);
    public async Task<Unit> Handle(ResetPasswordCommand r, CancellationToken ct) { await _s.ResetPasswordAsync(r.Id, r.Body, ct); return Unit.Value; }
}

// ---- roles and menus -------------------------------------------------------------------------------------------
public record ListRolesQuery : IRequest<IReadOnlyList<RoleDto>>;
public record AccessCatalogueQuery : IRequest<AccessCatalogueDto>;
public record GetRoleQuery(string Id) : IRequest<RoleAccessDto>;
public record CreateRoleCommand(SaveRoleRequest Body) : IRequest<RoleDto>;
public record SetRoleAccessCommand(string Id, SetRoleAccessRequest Body) : IRequest<RoleAccessDto>;
public record DeleteRoleCommand(string Id) : IRequest<Unit>;

public sealed class RoleHandlers :
    IRequestHandler<ListRolesQuery, IReadOnlyList<RoleDto>>,
    IRequestHandler<AccessCatalogueQuery, AccessCatalogueDto>,
    IRequestHandler<GetRoleQuery, RoleAccessDto>,
    IRequestHandler<CreateRoleCommand, RoleDto>,
    IRequestHandler<SetRoleAccessCommand, RoleAccessDto>,
    IRequestHandler<DeleteRoleCommand, Unit>
{
    private readonly IRoleService _s;
    public RoleHandlers(IRoleService s) => _s = s;

    public Task<IReadOnlyList<RoleDto>> Handle(ListRolesQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<AccessCatalogueDto> Handle(AccessCatalogueQuery r, CancellationToken ct) => _s.CatalogueAsync(ct);
    public Task<RoleAccessDto> Handle(GetRoleQuery r, CancellationToken ct) => _s.GetAsync(r.Id, ct);
    public Task<RoleDto> Handle(CreateRoleCommand r, CancellationToken ct) => _s.CreateAsync(r.Body, ct);
    public Task<RoleAccessDto> Handle(SetRoleAccessCommand r, CancellationToken ct) => _s.SetAccessAsync(r.Id, r.Body, ct);
    public async Task<Unit> Handle(DeleteRoleCommand r, CancellationToken ct) { await _s.DeleteAsync(r.Id, ct); return Unit.Value; }
}

// ---- branches, audit, dashboard --------------------------------------------------------------------------------
public record ListBranchesQuery(Guid? ClientId) : IRequest<IReadOnlyList<BranchDto>>;
public record GetBranchQuery(Guid Id) : IRequest<BranchDto>;
public record CreateBranchCommand(SaveBranchRequest Body) : IRequest<BranchDto>;
public record UpdateBranchCommand(Guid Id, SaveBranchRequest Body) : IRequest<BranchDto>;
public record ListAuditQuery(string? Search, int Page, int PageSize) : IRequest<PagedResult<AuditDto>>;
public record DashboardQuery : IRequest<DashboardDto>;

public sealed class BranchHandlers :
    IRequestHandler<ListBranchesQuery, IReadOnlyList<BranchDto>>,
    IRequestHandler<GetBranchQuery, BranchDto>,
    IRequestHandler<CreateBranchCommand, BranchDto>,
    IRequestHandler<UpdateBranchCommand, BranchDto>
{
    private readonly IBranchService _s;
    public BranchHandlers(IBranchService s) => _s = s;

    public Task<IReadOnlyList<BranchDto>> Handle(ListBranchesQuery r, CancellationToken ct) => _s.ListAsync(r.ClientId, ct);
    public Task<BranchDto> Handle(GetBranchQuery r, CancellationToken ct) => _s.GetAsync(r.Id, ct);
    public Task<BranchDto> Handle(CreateBranchCommand r, CancellationToken ct) => _s.CreateAsync(r.Body, ct);
    public Task<BranchDto> Handle(UpdateBranchCommand r, CancellationToken ct) => _s.UpdateAsync(r.Id, r.Body, ct);
}

public sealed class ReadHandlers :
    IRequestHandler<ListAuditQuery, PagedResult<AuditDto>>,
    IRequestHandler<DashboardQuery, DashboardDto>
{
    private readonly IAuditService _audit;
    private readonly IDashboardService _dashboard;
    public ReadHandlers(IAuditService audit, IDashboardService dashboard) { _audit = audit; _dashboard = dashboard; }

    public Task<PagedResult<AuditDto>> Handle(ListAuditQuery r, CancellationToken ct) => _audit.ListAsync(r.Search, r.Page, r.PageSize, ct);
    public Task<DashboardDto> Handle(DashboardQuery r, CancellationToken ct) => _dashboard.GetAsync(ct);
}
