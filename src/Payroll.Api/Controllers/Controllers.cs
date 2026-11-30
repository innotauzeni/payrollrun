using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Application.Security;

namespace Payroll.Api.Controllers;

[ApiController]
public abstract class ApiController : ControllerBase
{
    private ISender? _mediator;
    protected ISender Mediator => _mediator ??= HttpContext.RequestServices.GetRequiredService<ISender>();

    protected async Task<IActionResult> Remove(RecordKind kind, Guid id, CancellationToken ct)
    {
        await Mediator.Send(new DeleteRecordCommand(kind, id), ct);
        return NoContent();
    }
}

[Route("api/v1/auth")]
[Authorize]
public sealed class AuthController : ApiController
{
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("login")]
    public Task<AuthResult> Login(LoginRequest body, CancellationToken ct) => Mediator.Send(new LoginCommand(body), ct);

    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting("login")]
    public Task<AuthResult> Refresh(RefreshRequest body, CancellationToken ct) => Mediator.Send(new RefreshCommand(body.RefreshToken), ct);

    /// <summary>Anonymous so that signing out still works after the access token has expired.</summary>
    [HttpPost("logout"), AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest body, CancellationToken ct)
    {
        await Mediator.Send(new LogoutCommand(body.RefreshToken), ct);
        return NoContent();
    }

    [HttpPost("change-password"), EnableRateLimiting("login")]
    public Task<AuthResult> ChangePassword(ChangePasswordRequest body, CancellationToken ct) => Mediator.Send(new ChangePasswordCommand(UserId, body), ct);

    [HttpPut("profile"), EnableRateLimiting("login")]
    public Task<AuthResult> Profile(UpdateProfileRequest body, CancellationToken ct) => Mediator.Send(new UpdateProfileCommand(UserId, body), ct);

    [HttpGet("me")]
    public Task<MeDto> Me(CancellationToken ct) => Mediator.Send(new MeQuery(UserId), ct);
}

[Route("api/v1/clients")]
[HasPermission(Perm.ClientsManage)]
public sealed class ClientsController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<ClientDto>> List(CancellationToken ct) => Mediator.Send(new ListClientsQuery(), ct);
    [HttpPost] public Task<ClientDto> Create(CreateClientRequest body, CancellationToken ct) => Mediator.Send(new CreateClientCommand(body), ct);
    [HttpPut("{id:guid}")] public Task<ClientDto> Update(Guid id, SaveClientRequest body, CancellationToken ct) => Mediator.Send(new UpdateClientCommand(id, body), ct);
    [HttpDelete("{id:guid}")] public Task<IActionResult> Delete(Guid id, CancellationToken ct) => Remove(RecordKind.Company, id, ct);
    [HttpPut("{id:guid}/active")] public Task<ClientDto> SetActive(Guid id, [FromBody] bool active, CancellationToken ct) => Mediator.Send(new SetClientActiveCommand(id, active), ct);
}

[Route("api/v1/numbering")]
[HasPermission(Perm.SettingsManage)]
public sealed class NumberingController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<SequenceDto>> List(CancellationToken ct) => Mediator.Send(new SequencesQuery(), ct);
    [HttpPut("{type}")] public Task<SequenceDto> Save(string type, SaveSequenceRequest body, CancellationToken ct) => Mediator.Send(new SaveSequenceCommand(type, body), ct);
}

[Route("api/v1/users")]
[HasPermission(Perm.UsersManage)]
public sealed class UsersController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<UserDto>> List(Guid? clientId, CancellationToken ct) => Mediator.Send(new ListUsersQuery(clientId), ct);
    [HttpGet("roles")] public Task<IReadOnlyList<RoleDto>> Roles(CancellationToken ct) => Mediator.Send(new AssignableRolesQuery(), ct);
    [HttpPost] public Task<UserDto> Create(CreateUserRequest body, CancellationToken ct) => Mediator.Send(new CreateUserCommand(body), ct);
    [HttpPut("{id}")] public Task<UserDto> Update(string id, UpdateUserRequest body, CancellationToken ct) => Mediator.Send(new UpdateUserCommand(id, body), ct);

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await Mediator.Send(new DeleteUserCommand(id), ct);
        return NoContent();
    }

    [HttpPost("{id}/reset-password")]
    public async Task<IActionResult> ResetPassword(string id, ResetPasswordRequest body, CancellationToken ct)
    {
        await Mediator.Send(new ResetPasswordCommand(id, body), ct);
        return NoContent();
    }
}

[Route("api/v1/roles")]
[HasPermission(Perm.RolesManage)]
public sealed class RolesController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<RoleDto>> List(CancellationToken ct) => Mediator.Send(new ListRolesQuery(), ct);
    [HttpGet("catalogue")] public Task<AccessCatalogueDto> Catalogue(CancellationToken ct) => Mediator.Send(new AccessCatalogueQuery(), ct);
    [HttpGet("{id}")] public Task<RoleAccessDto> Get(string id, CancellationToken ct) => Mediator.Send(new GetRoleQuery(id), ct);
    [HttpPost] public Task<RoleDto> Create(SaveRoleRequest body, CancellationToken ct) => Mediator.Send(new CreateRoleCommand(body), ct);
    [HttpPut("{id}/access")] public Task<RoleAccessDto> SetAccess(string id, SetRoleAccessRequest body, CancellationToken ct) => Mediator.Send(new SetRoleAccessCommand(id, body), ct);

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await Mediator.Send(new DeleteRoleCommand(id), ct);
        return NoContent();
    }
}

[Route("api/v1/branches")]
[Authorize]
public sealed class BranchesController : ApiController
{
    [HttpGet, HasPermission(Perm.BranchesView)]
    public Task<IReadOnlyList<BranchDto>> List(Guid? clientId, CancellationToken ct) => Mediator.Send(new ListBranchesQuery(clientId), ct);

    [HttpGet("{id:guid}"), HasPermission(Perm.BranchesView)]
    public Task<BranchDto> Get(Guid id, CancellationToken ct) => Mediator.Send(new GetBranchQuery(id), ct);

    [HttpPost, HasPermission(Perm.BranchesManage)]
    public Task<BranchDto> Create(SaveBranchRequest body, CancellationToken ct) => Mediator.Send(new CreateBranchCommand(body), ct);

    [HttpDelete("{id:guid}"), HasPermission(Perm.BranchesManage)] public Task<IActionResult> Delete(Guid id, CancellationToken ct) => Remove(RecordKind.Branch, id, ct);

    [HttpPut("{id:guid}"), HasPermission(Perm.BranchesManage)]
    public Task<BranchDto> Update(Guid id, SaveBranchRequest body, CancellationToken ct) => Mediator.Send(new UpdateBranchCommand(id, body), ct);
}

[Route("api/v1/audit")]
[HasPermission(Perm.AuditView)]
public sealed class AuditController : ApiController
{
    [HttpGet]
    public Task<PagedResult<AuditDto>> List(string? search, CancellationToken ct, int page = 1, int pageSize = 50) =>
        Mediator.Send(new ListAuditQuery(search, page, pageSize), ct);
}

[Route("api/v1/dashboard")]
[HasPermission(Perm.DashboardView)]
public sealed class DashboardController : ApiController
{
    [HttpGet] public Task<DashboardDto> Get(CancellationToken ct) => Mediator.Send(new DashboardQuery(), ct);
}
