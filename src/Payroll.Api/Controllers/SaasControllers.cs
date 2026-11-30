using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Application.Security;

namespace Payroll.Api.Controllers;

[Route("api/v1/opening")]
[HasPermission(Perm.PayView)]
public sealed class OpeningController : ApiController
{
    private const int MaxUpload = 5 * 1024 * 1024;

    [HttpGet] public Task<IReadOnlyList<OpeningDto>> List(int year, CancellationToken ct) => Mediator.Send(new OpeningListQuery(year), ct);
    [HttpPost, HasPermission(Perm.PayManage)] public Task<OpeningDto> Add(SaveOpeningRequest body, CancellationToken ct) => Mediator.Send(new SaveOpeningCommand(null, body), ct);
    [HttpPut("{id:guid}"), HasPermission(Perm.PayManage)] public Task<OpeningDto> Save(Guid id, SaveOpeningRequest body, CancellationToken ct) => Mediator.Send(new SaveOpeningCommand(id, body), ct);
    [HttpDelete("{id:guid}"), HasPermission(Perm.PayManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await Mediator.Send(new DeleteOpeningCommand(id), ct); return NoContent(); }

    [HttpGet("template"), HasPermission(Perm.PayManage)]
    public async Task<IActionResult> Template(CancellationToken ct) =>
        File(await Mediator.Send(new OpeningTemplateQuery(), ct), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "opening-balances.xlsx");

    /// <summary>The workbook carries leave and loans too, so it needs the rights for both.</summary>
    [HttpPost("import"), HasPermission(Perm.PayManage), HasPermission(Perm.LeaveManage)]
    [RequestSizeLimit(MaxUpload + 64 * 1024)]
    public async Task<OpeningImportResult> Import(IFormFile file, CancellationToken ct, [FromQuery] bool checkOnly = true)
    {
        if (file.Length is 0 or > MaxUpload) throw new AppException("Upload an .xlsx file of at most 5 MB.");
        await using var stream = file.OpenReadStream();
        return await Mediator.Send(new ImportOpeningCommand(stream, checkOnly), ct);
    }
}

[Route("api/v1/billing")]
[HasPermission(Perm.BillingView)]
public sealed class BillingController : ApiController
{
    [HttpGet] public Task<BillingDto> Mine(CancellationToken ct) => Mediator.Send(new MyBillingQuery(), ct);
    [HttpPost("invoices")] public Task<InvoiceDto> Raise(CancellationToken ct) => Mediator.Send(new RaiseInvoiceCommand(), ct);
    [HttpPost("invoices/{id:guid}/pay")] public Task<PaymentStart> Pay(Guid id, CancellationToken ct) => Mediator.Send(new PayInvoiceCommand(id), ct);
    [HttpPost("invoices/{id:guid}/check")] public Task<InvoiceDto> Check(Guid id, CancellationToken ct) => Mediator.Send(new CheckInvoiceCommand(id), ct);

    /// <summary>Called by Paynow. The message is signed, and the payment is confirmed with Paynow before it counts.</summary>
    [HttpPost("paynow/result"), AllowAnonymous]
    [Consumes("application/x-www-form-urlencoded")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> PaynowResult(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        await Mediator.Send(new GatewayResultCommand(form.Select(f => new KeyValuePair<string, string>(f.Key, f.Value.ToString())).ToList()), ct);
        return Ok();   // the same answer whatever was sent
    }
}

[Route("api/v1/plans")]
[HasPermission(Perm.PlansManage)]
public sealed class PlansController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<PlanDto>> List(CancellationToken ct) => Mediator.Send(new PlansQuery(), ct);
    [HttpPost] public Task<PlanDto> Add(SavePlanRequest body, CancellationToken ct) => Mediator.Send(new SavePlanCommand(null, body), ct);
    [HttpPut("{id:guid}")] public Task<PlanDto> Save(Guid id, SavePlanRequest body, CancellationToken ct) => Mediator.Send(new SavePlanCommand(id, body), ct);
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await Mediator.Send(new DeletePlanCommand(id), ct); return NoContent(); }
    [HttpGet("settings")] public Task<PlatformSettingsDto> Settings(CancellationToken ct) => Mediator.Send(new PlatformSettingsQuery(), ct);
    [HttpPut("settings")] public Task<PlatformSettingsDto> SaveSettings(PlatformSettingsDto body, CancellationToken ct) => Mediator.Send(new SavePlatformSettingsCommand(body), ct);
    [HttpGet("subscriptions")] public Task<IReadOnlyList<SubscriptionDto>> Subscriptions(CancellationToken ct) => Mediator.Send(new SubscriptionsQuery(), ct);
    [HttpPut("subscriptions/{clientId:guid}")]
    public Task<SubscriptionDto> SaveSubscription(Guid clientId, SaveSubscriptionRequest body, CancellationToken ct) => Mediator.Send(new SaveSubscriptionCommand(clientId, body), ct);
    [HttpGet("invoices")] public Task<IReadOnlyList<InvoiceDto>> Invoices(CancellationToken ct) => Mediator.Send(new InvoicesQuery(), ct);
    [HttpPost("invoices/{id:guid}/paid")] public Task<InvoiceDto> Paid(Guid id, MarkPaidRequest body, CancellationToken ct) => Mediator.Send(new MarkPaidCommand(id, body), ct);
    [HttpPost("invoices/{id:guid}/void")] public Task<InvoiceDto> Void(Guid id, CancellationToken ct) => Mediator.Send(new VoidInvoiceCommand(id), ct);
}

[Route("api/v1/signup")]
[AllowAnonymous]
public sealed class SignUpController : ApiController
{
    [HttpGet] public Task<SignUpOptions> Options(CancellationToken ct) => Mediator.Send(new SignUpOptionsQuery(), ct);
    [HttpPost, EnableRateLimiting("login")]
    public async Task<IActionResult> SignUp(SignUpRequest body, CancellationToken ct) { await Mediator.Send(new SignUpCommand(body), ct); return NoContent(); }
}

[Route("api/v1/users/{id}/companies")]
[HasPermission(Perm.PlansManage)]
public sealed class CompanyAccessController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<Guid>> Get(string id, CancellationToken ct) => Mediator.Send(new CompanyAccessQuery(id), ct);
    [HttpPut] public Task<IReadOnlyList<Guid>> Set(string id, [FromBody] List<Guid> companies, CancellationToken ct) => Mediator.Send(new SetCompanyAccessCommand(id, companies), ct);
}
