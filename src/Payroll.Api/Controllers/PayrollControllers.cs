using MediatR;
using Microsoft.AspNetCore.Mvc;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Application.Security;

namespace Payroll.Api.Controllers;

[Route("api/v1/setup")]
[HasPermission(Perm.SetupView)]
public sealed class SetupController : ApiController
{
    [HttpGet("company")] public Task<CompanySettingsDto> Settings(CancellationToken ct) => Mediator.Send(new GetSettingsQuery(), ct);
    [HttpPut("company"), HasPermission(Perm.SetupManage)]
    public Task<CompanySettingsDto> SaveSettings(CompanySettingsDto body, CancellationToken ct) => Mediator.Send(new SaveSettingsCommand(body), ct);

    [HttpGet("lists/{kind}")] public Task<IReadOnlyList<LookupDto>> Lookups(LookupKind kind, CancellationToken ct) => Mediator.Send(new ListLookupsQuery(kind), ct);
    [HttpPost("lists/{kind}"), HasPermission(Perm.SetupManage)]
    public Task<LookupDto> AddLookup(LookupKind kind, SaveLookupRequest body, CancellationToken ct) => Mediator.Send(new SaveLookupCommand(kind, null, body), ct);
    [HttpPut("lists/{kind}/{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<LookupDto> SaveLookup(LookupKind kind, Guid id, SaveLookupRequest body, CancellationToken ct) => Mediator.Send(new SaveLookupCommand(kind, id, body), ct);

    [HttpDelete("lists/{kind}/{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<IActionResult> DeleteLookup(LookupKind kind, Guid id, CancellationToken ct) => Remove(kind switch
    {
        LookupKind.Departments => RecordKind.Department, LookupKind.CostCentres => RecordKind.CostCentre, LookupKind.Grades => RecordKind.Grade,
        LookupKind.JobTitles => RecordKind.JobTitle, LookupKind.LabourBodies => RecordKind.LabourBody, _ => RecordKind.Bank,
    }, id, ct);
    [HttpDelete("currencies/{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<IActionResult> DeleteCurrency(Guid id, CancellationToken ct) => Remove(RecordKind.Currency, id, ct);
    [HttpDelete("pay-groups/{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<IActionResult> DeletePayGroup(Guid id, CancellationToken ct) => Remove(RecordKind.PayGroup, id, ct);

    [HttpGet("currencies")] public Task<IReadOnlyList<CurrencyDto>> Currencies(CancellationToken ct) => Mediator.Send(new ListCurrenciesQuery(), ct);
    [HttpPost("currencies"), HasPermission(Perm.SetupManage)]
    public Task<CurrencyDto> AddCurrency(SaveCurrencyRequest body, CancellationToken ct) => Mediator.Send(new SaveCurrencyCommand(null, body), ct);
    [HttpPut("currencies/{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<CurrencyDto> SaveCurrency(Guid id, SaveCurrencyRequest body, CancellationToken ct) => Mediator.Send(new SaveCurrencyCommand(id, body), ct);

    [HttpGet("rates")] public Task<IReadOnlyList<ExchangeRateDto>> Rates(CancellationToken ct) => Mediator.Send(new ListRatesQuery(), ct);
    [HttpPost("rates"), HasPermission(Perm.SetupManage)]
    public Task<ExchangeRateDto> SaveRate(SaveExchangeRateRequest body, CancellationToken ct) => Mediator.Send(new SaveRateCommand(body), ct);
    [HttpDelete("rates/{id:guid}"), HasPermission(Perm.SetupManage)]
    public async Task<IActionResult> DeleteRate(Guid id, CancellationToken ct)
    {
        await Mediator.Send(new DeleteRateCommand(id), ct);
        return NoContent();
    }

    [HttpGet("pay-groups")] public Task<IReadOnlyList<PayGroupDto>> PayGroups(CancellationToken ct) => Mediator.Send(new ListPayGroupsQuery(), ct);
    [HttpPost("pay-groups"), HasPermission(Perm.SetupManage)]
    public Task<PayGroupDto> AddPayGroup(SavePayGroupRequest body, CancellationToken ct) => Mediator.Send(new SavePayGroupCommand(null, body), ct);
    [HttpPut("pay-groups/{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<PayGroupDto> SavePayGroup(Guid id, SavePayGroupRequest body, CancellationToken ct) => Mediator.Send(new SavePayGroupCommand(id, body), ct);

    [HttpGet("pay-groups/{id:guid}/periods/{year:int}")]
    public Task<IReadOnlyList<PayPeriodDto>> Periods(Guid id, int year, CancellationToken ct) => Mediator.Send(new ListPeriodsQuery(id, year), ct);
    [HttpPost("pay-groups/{id:guid}/periods/{year:int}"), HasPermission(Perm.SetupManage)]
    public Task<IReadOnlyList<PayPeriodDto>> Generate(Guid id, int year, CancellationToken ct) => Mediator.Send(new GeneratePeriodsCommand(id, year), ct);
    [HttpPut("periods/{id:guid}/pay-date"), HasPermission(Perm.SetupManage)]
    public Task<PayPeriodDto> PayDate(Guid id, [FromBody] DateOnly payDate, CancellationToken ct) => Mediator.Send(new SetPayDateCommand(id, payDate), ct);
}

[Route("api/v1/transaction-codes")]
[HasPermission(Perm.SetupView)]
public sealed class TransactionCodesController : ApiController
{
    [HttpDelete("{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<IActionResult> Delete(Guid id, CancellationToken ct) => Remove(RecordKind.TransactionCode, id, ct);

    [HttpGet] public Task<IReadOnlyList<TransactionCodeDto>> List(CancellationToken ct) => Mediator.Send(new ListTransactionCodesQuery(), ct);
    [HttpPost, HasPermission(Perm.SetupManage)]
    public Task<TransactionCodeDto> Add(SaveTransactionCodeRequest body, CancellationToken ct) => Mediator.Send(new SaveTransactionCodeCommand(null, body), ct);
    [HttpPut("{id:guid}"), HasPermission(Perm.SetupManage)]
    public Task<TransactionCodeDto> Save(Guid id, SaveTransactionCodeRequest body, CancellationToken ct) => Mediator.Send(new SaveTransactionCodeCommand(id, body), ct);
}

[Route("api/v1/settings")]
[Microsoft.AspNetCore.Authorization.Authorize]
public sealed class GeneralSettingsController : ApiController
{
    /// <summary>Every signed-in user needs the look that applies to them.</summary>
    [HttpGet("appearance")] public Task<GeneralSettingsDto> Appearance(CancellationToken ct) => Mediator.Send(new EffectiveSettingsQuery(), ct);
    [HttpGet("general"), HasPermission(Perm.SettingsManage)] public Task<GeneralSettingsDto> Own(CancellationToken ct) => Mediator.Send(new OwnSettingsQuery(), ct);
    [HttpPut("general"), HasPermission(Perm.SettingsManage)]
    public Task<GeneralSettingsDto> Save(GeneralSettingsDto body, CancellationToken ct) => Mediator.Send(new SaveGeneralSettingsCommand(body), ct);
}

[Route("api/v1/payroll-runs")]
[HasPermission(Perm.PayrollView)]
public sealed class PayrollRunsController : ApiController
{
    private async Task<IActionResult> Download(IRequest<Payroll.Application.Features.FileResult> query, CancellationToken ct)
    {
        var file = await Mediator.Send(query, ct);
        return File(file.Content, file.ContentType, file.Name);
    }

    private Task<RunDto> Act(Guid id, RunAction action, CancellationToken ct) => Mediator.Send(new RunActionCommand(id, action), ct);

    [HttpGet] public Task<IReadOnlyList<RunListItem>> List(int year, CancellationToken ct) => Mediator.Send(new ListRunsQuery(year), ct);
    [HttpPost, HasPermission(Perm.PayrollRun)]
    public Task<RunDto> Create([FromBody] Guid payPeriodId, CancellationToken ct) => Mediator.Send(new CreateRunCommand(payPeriodId), ct);
    [HttpGet("{id:guid}")] public Task<RunDto> Get(Guid id, CancellationToken ct) => Mediator.Send(new GetRunQuery(id), ct);
    [HttpDelete("{id:guid}"), HasPermission(Perm.PayrollRun)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await Mediator.Send(new DeleteRunCommand(id), ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/units")] public Task<IReadOnlyList<UnitRow>> Units(Guid id, CancellationToken ct) => Mediator.Send(new RunUnitsQuery(id), ct);
    [HttpPut("{id:guid}/units"), HasPermission(Perm.PayrollRun)]
    public Task<IReadOnlyList<UnitRow>> SaveUnits(Guid id, List<UnitEntry> body, CancellationToken ct) => Mediator.Send(new SaveRunUnitsCommand(id, body), ct);

    [HttpGet("{id:guid}/one-offs")] public Task<IReadOnlyList<AdjustmentDto>> OneOffs(Guid id, CancellationToken ct) => Mediator.Send(new AdjustmentsQuery(id), ct);
    [HttpPost("{id:guid}/one-offs"), HasPermission(Perm.PayrollRun)]
    public Task<IReadOnlyList<AdjustmentDto>> AddOneOff(Guid id, SaveRunAdjustmentRequest body, CancellationToken ct) => Mediator.Send(new AddAdjustmentCommand(id, body), ct);
    [HttpDelete("{id:guid}/one-offs/{oneOffId:guid}"), HasPermission(Perm.PayrollRun)]
    public Task<IReadOnlyList<AdjustmentDto>> RemoveOneOff(Guid id, Guid oneOffId, CancellationToken ct) => Mediator.Send(new RemoveAdjustmentCommand(id, oneOffId), ct);

    [HttpPost("{id:guid}/calculate"), HasPermission(Perm.PayrollRun)] public Task<RunDto> Calculate(Guid id, CancellationToken ct) => Act(id, RunAction.Calculate, ct);
    [HttpPost("{id:guid}/submit"), HasPermission(Perm.PayrollRun)] public Task<RunDto> Submit(Guid id, CancellationToken ct) => Act(id, RunAction.Submit, ct);
    [HttpPost("{id:guid}/return"), HasPermission(Perm.PayrollApprove)] public Task<RunDto> Return(Guid id, CancellationToken ct) => Act(id, RunAction.Return, ct);
    [HttpPost("{id:guid}/approve"), HasPermission(Perm.PayrollApprove)] public Task<RunDto> Approve(Guid id, CancellationToken ct) => Act(id, RunAction.Approve, ct);
    [HttpPost("{id:guid}/reopen"), HasPermission(Perm.PayrollApprove)] public Task<RunDto> Reopen(Guid id, CancellationToken ct) => Act(id, RunAction.Reopen, ct);
    [HttpPost("{id:guid}/close"), HasPermission(Perm.PayrollApprove)] public Task<RunDto> Close(Guid id, CancellationToken ct) => Act(id, RunAction.Close, ct);

    [HttpGet("{id:guid}/payslips/{payslipId:guid}")]
    public Task<PayslipDto> Payslip(Guid id, Guid payslipId, CancellationToken ct) => Mediator.Send(new PayslipQuery(id, payslipId), ct);
    [HttpGet("{id:guid}/payslips/{payslipId:guid}/pdf")]
    public Task<IActionResult> PayslipPdf(Guid id, Guid payslipId, CancellationToken ct) => Download(new PayslipPdfQuery(id, payslipId), ct);
    [HttpGet("{id:guid}/payslips.pdf")] public Task<IActionResult> AllPayslips(Guid id, CancellationToken ct) => Download(new PayslipPdfQuery(id, null), ct);
    [HttpGet("{id:guid}/payments"), HasPermission(Perm.PaymentsExport)]
    public Task<IActionResult> Payments(Guid id, string currency, Payroll.Domain.Entities.PaymentMethod method, CancellationToken ct) =>
        Download(new PaymentFileQuery(id, currency, method), ct);
    [HttpGet("{id:guid}/report")] public Task<RunReport> Report(Guid id, CancellationToken ct) => Mediator.Send(new RunReportQuery(id), ct);
    [HttpGet("{id:guid}/summary.csv")] public Task<IActionResult> Summary(Guid id, CancellationToken ct) => Download(new RunSummaryCsvQuery(id), ct);
}

[Route("api/v1/returns")]
[HasPermission(Perm.ReturnsView)]
public sealed class ReturnsController : ApiController
{
    private async Task<IActionResult> Download(IRequest<Payroll.Application.Features.FileResult> query, CancellationToken ct)
    {
        var file = await Mediator.Send(query, ct);
        return File(file.Content, file.ContentType, file.Name);
    }

    [HttpGet("{kind}")]
    public Task<ReturnDto> Get(Payroll.Domain.Entities.ReturnKind kind, int year, CancellationToken ct, int month = 0, string? currency = null) =>
        Mediator.Send(new ReturnDataQuery(new ReturnQuery(kind, year, month, currency)), ct);
    [HttpGet("{kind}/csv")]
    public Task<IActionResult> Csv(Payroll.Domain.Entities.ReturnKind kind, int year, CancellationToken ct, int month = 0, string? currency = null) =>
        Download(new ReturnCsvQuery(new ReturnQuery(kind, year, month, currency)), ct);
    [HttpGet("{kind}/columns")] public Task<LayoutDto> Columns(Payroll.Domain.Entities.ReturnKind kind, CancellationToken ct) => Mediator.Send(new ReturnLayoutQuery(kind), ct);
    [HttpPut("{kind}/columns"), HasPermission(Perm.ReturnsManage)]
    public Task<LayoutDto> SaveColumns(Payroll.Domain.Entities.ReturnKind kind, List<ReturnColumn> body, CancellationToken ct) =>
        Mediator.Send(new SaveReturnLayoutCommand(kind, body), ct);
    [HttpGet("certificates")]
    public Task<IActionResult> Certificates(int year, CancellationToken ct, Guid? employeeId = null) => Download(new CertificatesQuery(year, employeeId), ct);
}

[Route("api/v1/ledger")]
[HasPermission(Perm.LedgerView)]
public sealed class LedgerController : ApiController
{
    [HttpGet("mappings")] public Task<IReadOnlyList<LedgerCodeDto>> Mappings(CancellationToken ct) => Mediator.Send(new LedgerMappingsQuery(), ct);
    [HttpPut("mappings/{code}"), HasPermission(Perm.LedgerManage)]
    public Task<LedgerCodeDto> Save(string code, SaveMappingRequest body, CancellationToken ct) => Mediator.Send(new SaveLedgerMappingCommand(code, body), ct);
    [HttpGet("runs/{id:guid}")] public Task<Payroll.Application.Engine.Journal> Journal(Guid id, CancellationToken ct) => Mediator.Send(new RunJournalQuery(id), ct);
    [HttpGet("runs/{id:guid}/csv")]
    public async Task<IActionResult> Csv(Guid id, CancellationToken ct)
    {
        var file = await Mediator.Send(new RunJournalCsvQuery(id), ct);
        return File(file.Content, file.ContentType, file.Name);
    }
}

[Route("api/v1/loans")]
[HasPermission(Perm.PayView)]
public sealed class LoansController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<LoanDto>> List(CancellationToken ct) => Mediator.Send(new LoansQuery(), ct);
    [HttpPost, HasPermission(Perm.PayManage)] public Task<LoanDto> Add(SaveLoanRequest body, CancellationToken ct) => Mediator.Send(new SaveLoanCommand(null, body), ct);
    [HttpPut("{id:guid}"), HasPermission(Perm.PayManage)] public Task<LoanDto> Save(Guid id, SaveLoanRequest body, CancellationToken ct) => Mediator.Send(new SaveLoanCommand(id, body), ct);
    [HttpDelete("{id:guid}"), HasPermission(Perm.PayManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await Mediator.Send(new DeleteLoanCommand(id), ct); return NoContent(); }
    [HttpGet("{id:guid}/statement")] public Task<IReadOnlyList<LoanEntryDto>> Statement(Guid id, CancellationToken ct) => Mediator.Send(new LoanStatementQuery(id), ct);
    [HttpPost("{id:guid}/payments"), HasPermission(Perm.PayManage)]
    public Task<LoanDto> Pay(Guid id, LoanPaymentRequest body, CancellationToken ct) => Mediator.Send(new PayLoanCommand(id, body), ct);
}

[Route("api/v1/leave")]
[HasPermission(Perm.LeaveView)]
public sealed class LeaveController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<LeaveDto>> List(CancellationToken ct) => Mediator.Send(new LeaveListQuery(), ct);
    [HttpPost, HasPermission(Perm.LeaveManage)] public Task<LeaveDto> Add(SaveLeaveRequest body, CancellationToken ct) => Mediator.Send(new SaveLeaveCommand(null, body), ct);
    [HttpPut("{id:guid}"), HasPermission(Perm.LeaveManage)] public Task<LeaveDto> Save(Guid id, SaveLeaveRequest body, CancellationToken ct) => Mediator.Send(new SaveLeaveCommand(id, body), ct);
    [HttpPost("{id:guid}/status/{status}"), HasPermission(Perm.LeaveManage)]
    public Task<LeaveDto> Decide(Guid id, Payroll.Domain.Entities.LeaveStatus status, CancellationToken ct) => Mediator.Send(new DecideLeaveCommand(id, status), ct);
    [HttpDelete("{id:guid}"), HasPermission(Perm.LeaveManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await Mediator.Send(new DeleteLeaveCommand(id), ct); return NoContent(); }
    [HttpGet("balances")] public Task<IReadOnlyList<LeaveBalanceDto>> Balances(DateOnly asAt, CancellationToken ct, Guid? employeeId = null) => Mediator.Send(new LeaveBalancesQuery(asAt, employeeId), ct);
    [HttpPost("adjustments"), HasPermission(Perm.LeaveManage)]
    public async Task<IActionResult> Adjust(SaveAdjustmentRequest body, CancellationToken ct) { await Mediator.Send(new AdjustLeaveCommand(body), ct); return NoContent(); }
    [HttpGet("employees")] public Task<IReadOnlyList<PickerEmployee>> Employees(CancellationToken ct) => Mediator.Send(new PickerQuery(), ct);

    [HttpGet("types")] public Task<IReadOnlyList<LeaveTypeDto>> Types(CancellationToken ct) => Mediator.Send(new LeaveTypesQuery(), ct);
    [HttpPost("types"), HasPermission(Perm.LeaveManage)] public Task<LeaveTypeDto> AddType(SaveLeaveTypeRequest body, CancellationToken ct) => Mediator.Send(new SaveLeaveTypeCommand(null, body), ct);
    [HttpPut("types/{id:guid}"), HasPermission(Perm.LeaveManage)] public Task<LeaveTypeDto> SaveType(Guid id, SaveLeaveTypeRequest body, CancellationToken ct) => Mediator.Send(new SaveLeaveTypeCommand(id, body), ct);
    [HttpDelete("types/{id:guid}"), HasPermission(Perm.LeaveManage)]
    public async Task<IActionResult> DeleteType(Guid id, CancellationToken ct) { await Mediator.Send(new DeleteLeaveTypeCommand(id), ct); return NoContent(); }
    [HttpGet("holidays")] public Task<IReadOnlyList<HolidayDto>> Holidays(CancellationToken ct) => Mediator.Send(new HolidaysQuery(), ct);
    [HttpPost("holidays"), HasPermission(Perm.LeaveManage)] public Task<HolidayDto> AddHoliday(SaveHolidayRequest body, CancellationToken ct) => Mediator.Send(new SaveHolidayCommand(null, body), ct);
    [HttpPut("holidays/{id:guid}"), HasPermission(Perm.LeaveManage)] public Task<HolidayDto> SaveHoliday(Guid id, SaveHolidayRequest body, CancellationToken ct) => Mediator.Send(new SaveHolidayCommand(id, body), ct);
    [HttpDelete("holidays/{id:guid}"), HasPermission(Perm.LeaveManage)]
    public async Task<IActionResult> DeleteHoliday(Guid id, CancellationToken ct) { await Mediator.Send(new DeleteHolidayCommand(id), ct); return NoContent(); }
}

[Route("api/v1/pay-changes")]
[HasPermission(Perm.PayView)]
public sealed class PayChangesController : ApiController
{
    [HttpGet("employees")] public Task<IReadOnlyList<PickerEmployee>> Employees(CancellationToken ct) => Mediator.Send(new PickerQuery(), ct);
    [HttpPost("increase/preview"), HasPermission(Perm.PayManage)] public Task<IReadOnlyList<IncreaseRow>> Preview(IncreaseRequest body, CancellationToken ct) => Mediator.Send(new IncreaseCommand(body, false), ct);
    [HttpPost("increase"), HasPermission(Perm.PayManage)] public Task<IReadOnlyList<IncreaseRow>> Apply(IncreaseRequest body, CancellationToken ct) => Mediator.Send(new IncreaseCommand(body, true), ct);
    [HttpGet("{employeeId:guid}/final-pay"), HasPermission(Perm.EmployeesManage)]
    public Task<FinalPayDto> FinalPay(Guid employeeId, DateOnly date, CancellationToken ct) => Mediator.Send(new FinalPayQuery(employeeId, date), ct);
    [HttpPost("{employeeId:guid}/end-employment"), HasPermission(Perm.EmployeesManage), HasPermission(Perm.PayManage)]
    public async Task<IActionResult> End(Guid employeeId, EndEmploymentRequest body, CancellationToken ct) { await Mediator.Send(new EndEmploymentCommand(employeeId, body), ct); return NoContent(); }
    [HttpPost("{employeeId:guid}/gross-up")] public Task<GrossUpDto> GrossUp(Guid employeeId, GrossUpRequest body, CancellationToken ct) => Mediator.Send(new GrossUpCommand(employeeId, body), ct);
}

[Route("api/v1/self")]
[HasPermission(Perm.SelfService)]
public sealed class SelfController : ApiController
{
    private async Task<IActionResult> Download(IRequest<Payroll.Application.Features.FileResult> query, CancellationToken ct)
    {
        var file = await Mediator.Send(query, ct);
        return File(file.Content, file.ContentType, file.Name);
    }

    [HttpGet] public Task<MyOverview> Overview(CancellationToken ct) => Mediator.Send(new MyOverviewQuery(), ct);
    [HttpGet("options")] public Task<MyOptions> Options(CancellationToken ct) => Mediator.Send(new MyOptionsQuery(), ct);
    [HttpGet("payslips")] public Task<IReadOnlyList<MyPayslipItem>> Payslips(CancellationToken ct) => Mediator.Send(new MyPayslipsQuery(), ct);
    [HttpGet("payslips/{id:guid}")] public Task<PayslipDto> Payslip(Guid id, CancellationToken ct) => Mediator.Send(new MyPayslipQuery(id), ct);
    [HttpGet("payslips/{id:guid}/pdf")] public Task<IActionResult> Pdf(Guid id, CancellationToken ct) => Download(new MyPayslipPdfQuery(id), ct);
    [HttpGet("tax-statement")] public Task<IActionResult> TaxStatement(int year, CancellationToken ct) => Download(new MyTaxStatementQuery(year), ct);
    [HttpGet("leave")] public Task<MyLeave> Leave(CancellationToken ct) => Mediator.Send(new MyLeaveQuery(), ct);
    [HttpPost("leave")] public Task<MyLeave> Apply(MyLeaveRequest body, CancellationToken ct) => Mediator.Send(new ApplyLeaveCommand(body), ct);
    [HttpPost("leave/{id:guid}/cancel")] public Task<MyLeave> Cancel(Guid id, CancellationToken ct) => Mediator.Send(new CancelMyLeaveCommand(id), ct);
    [HttpPost("team-leave/{id:guid}")] public Task<MyLeave> Team(Guid id, [FromBody] bool approve, CancellationToken ct) => Mediator.Send(new DecideTeamLeaveCommand(id, approve), ct);
    [HttpGet("requests")] public Task<IReadOnlyList<RequestDto>> Requests(CancellationToken ct) => Mediator.Send(new MyRequestsQuery(), ct);
    [HttpPost("requests")] public Task<IReadOnlyList<RequestDto>> Create(NewRequest body, CancellationToken ct) => Mediator.Send(new CreateRequestCommand(body), ct);
    [HttpPost("requests/{id:guid}/cancel")] public Task<IReadOnlyList<RequestDto>> Withdraw(Guid id, CancellationToken ct) => Mediator.Send(new CancelRequestCommand(id), ct);
}

[Route("api/v1/requests")]
[HasPermission(Perm.RequestsManage)]
public sealed class RequestsController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<RequestDto>> List(CancellationToken ct) => Mediator.Send(new StaffRequestsQuery(), ct);
    [HttpGet("{id:guid}/unit-items")] public Task<IReadOnlyList<UnitItem>> UnitItems(Guid id, CancellationToken ct) => Mediator.Send(new RequestUnitItemsQuery(id), ct);
    [HttpPost("{id:guid}/decide")] public Task<RequestDto> Decide(Guid id, DecideRequest body, CancellationToken ct) => Mediator.Send(new DecideRequestCommand(id, body), ct);
}

/// <summary>Giving access shows a person an employee's pay, so it needs the right to see pay.</summary>
[Route("api/v1/employees/{id:guid}/access")]
[HasPermission(Perm.EmployeesManage)]
[HasPermission(Perm.PayView)]
public sealed class EmployeeAccessController : ApiController
{
    [HttpGet] public Task<AccessDto> Get(Guid id, CancellationToken ct) => Mediator.Send(new AccessQuery(id), ct);
    [HttpPost] public Task<AccessDto> Grant(Guid id, GrantAccessRequest body, CancellationToken ct) => Mediator.Send(new GrantAccessCommand(id, body), ct);
    [HttpDelete] public Task<AccessDto> Revoke(Guid id, CancellationToken ct) => Mediator.Send(new RevokeAccessCommand(id), ct);
    [HttpPut("manager")] public Task<AccessDto> Manager(Guid id, [FromBody] Guid? managerId, CancellationToken ct) => Mediator.Send(new SetManagerCommand(id, managerId), ct);
}

[Route("api/v1/tax-rules")]
[HasPermission(Perm.RulesView)]
public sealed class TaxRulesController : ApiController
{
    [HttpGet] public Task<IReadOnlyList<RuleSetDto>> List(CancellationToken ct) => Mediator.Send(new ListRuleSetsQuery(), ct);
    [HttpPost, HasPermission(Perm.RulesManage)]
    public Task<RuleSetDto> Add(SaveRuleSetRequest body, CancellationToken ct) => Mediator.Send(new SaveRuleSetCommand(null, body), ct);
    [HttpPut("{id:guid}"), HasPermission(Perm.RulesManage)]
    public Task<RuleSetDto> Save(Guid id, SaveRuleSetRequest body, CancellationToken ct) => Mediator.Send(new SaveRuleSetCommand(id, body), ct);
    [HttpPost("{id:guid}/approve"), HasPermission(Perm.RulesManage)]
    public Task<RuleSetDto> Approve(Guid id, CancellationToken ct) => Mediator.Send(new ApproveRuleSetCommand(id), ct);
    [HttpDelete("{id:guid}"), HasPermission(Perm.RulesManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await Mediator.Send(new DeleteRuleSetCommand(id), ct);
        return NoContent();
    }
}

[Route("api/v1/employees")]
[HasPermission(Perm.EmployeesView)]
public sealed class EmployeesController : ApiController
{
    private const int MaxUpload = 5 * 1024 * 1024;

    [HttpGet]
    public Task<PagedResult<EmployeeListItem>> List(string? search, Guid? payGroupId, CancellationToken ct, bool includeTerminated = false, int page = 1, int pageSize = 50) =>
        Mediator.Send(new ListEmployeesQuery(new EmployeeFilter(search, payGroupId, includeTerminated, page, pageSize)), ct);
    [HttpGet("options")] public Task<EmployeeOptions> Options(CancellationToken ct) => Mediator.Send(new EmployeeOptionsQuery(), ct);
    [HttpGet("{id:guid}")] public Task<EmployeeDto> Get(Guid id, CancellationToken ct) => Mediator.Send(new GetEmployeeQuery(id), ct);
    [HttpPost, HasPermission(Perm.EmployeesManage)]
    public Task<EmployeeDto> Create(EmployeeData body, CancellationToken ct) => Mediator.Send(new CreateEmployeeCommand(body), ct);
    [HttpPut("{id:guid}"), HasPermission(Perm.EmployeesManage)]
    public Task<EmployeeDto> Update(Guid id, EmployeeData body, CancellationToken ct) => Mediator.Send(new UpdateEmployeeCommand(id, body), ct);
    [HttpDelete("{id:guid}"), HasPermission(Perm.EmployeesManage), HasPermission(Perm.PayManage)]
    public Task<IActionResult> Delete(Guid id, CancellationToken ct) => Remove(RecordKind.Employee, id, ct);
    [HttpGet("{id:guid}/history")] public Task<IReadOnlyList<EmployeeChangeDto>> History(Guid id, CancellationToken ct) => Mediator.Send(new EmployeeHistoryQuery(id), ct);

    [HttpGet("{id:guid}/dependants")] public Task<IReadOnlyList<DependantDto>> Dependants(Guid id, CancellationToken ct) => Mediator.Send(new GetDependantsQuery(id), ct);
    [HttpPut("{id:guid}/dependants"), HasPermission(Perm.EmployeesManage)]
    public Task<IReadOnlyList<DependantDto>> SaveDependants(Guid id, List<DependantDto> body, CancellationToken ct) => Mediator.Send(new SaveDependantsCommand(id, body), ct);

    [HttpGet("{id:guid}/bank-accounts"), HasPermission(Perm.PayView)]
    public Task<IReadOnlyList<BankAccountDto>> Accounts(Guid id, CancellationToken ct) => Mediator.Send(new GetBankAccountsQuery(id), ct);
    [HttpPut("{id:guid}/bank-accounts"), HasPermission(Perm.PayView), HasPermission(Perm.PayManage)]
    public Task<IReadOnlyList<BankAccountDto>> SaveAccounts(Guid id, List<BankAccountDto> body, CancellationToken ct) => Mediator.Send(new SaveBankAccountsCommand(id, body), ct);

    [HttpGet("{id:guid}/items"), HasPermission(Perm.PayView)]
    public Task<IReadOnlyList<RecurringItemDto>> Items(Guid id, CancellationToken ct) => Mediator.Send(new GetRecurringItemsQuery(id), ct);
    [HttpPost("{id:guid}/items"), HasPermission(Perm.PayView), HasPermission(Perm.PayManage)]
    public Task<IReadOnlyList<RecurringItemDto>> AddItem(Guid id, SaveRecurringItemRequest body, CancellationToken ct) => Mediator.Send(new SaveRecurringItemCommand(id, null, body), ct);
    [HttpPut("{id:guid}/items/{itemId:guid}"), HasPermission(Perm.PayView), HasPermission(Perm.PayManage)]
    public Task<IReadOnlyList<RecurringItemDto>> SaveItem(Guid id, Guid itemId, SaveRecurringItemRequest body, CancellationToken ct) => Mediator.Send(new SaveRecurringItemCommand(id, itemId, body), ct);
    [HttpDelete("{id:guid}/items/{itemId:guid}"), HasPermission(Perm.PayView), HasPermission(Perm.PayManage)]
    public Task<IReadOnlyList<RecurringItemDto>> DeleteItem(Guid id, Guid itemId, CancellationToken ct) => Mediator.Send(new DeleteRecurringItemCommand(id, itemId), ct);

    [HttpPost("{id:guid}/calculate"), HasPermission(Perm.PayView)]
    public Task<CalculationDto> Calculate(Guid id, CalculateRequest body, CancellationToken ct) => Mediator.Send(new PreviewPayCommand(id, body), ct);

    [HttpGet("import/template"), HasPermission(Perm.EmployeesImport)]
    public async Task<IActionResult> Template(CancellationToken ct) =>
        File(await Mediator.Send(new ImportTemplateQuery(), ct), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "employee-import.xlsx");

    /// <summary>An import writes pay and bank details, so it needs the right to change them too.</summary>
    [HttpPost("import"), HasPermission(Perm.EmployeesImport), HasPermission(Perm.EmployeesManage), HasPermission(Perm.PayView), HasPermission(Perm.PayManage)]
    [RequestSizeLimit(MaxUpload + 64 * 1024)]
    public async Task<ImportResult> Import(IFormFile file, CancellationToken ct, [FromQuery] bool checkOnly = true, [FromQuery] bool createMissingLookups = false)
    {
        if (file.Length is 0 or > MaxUpload) throw new AppException("Upload an .xlsx file of at most 5 MB.");
        await using var stream = file.OpenReadStream();
        return await Mediator.Send(new ImportEmployeesCommand(stream, checkOnly, createMissingLookups), ct);
    }
}
