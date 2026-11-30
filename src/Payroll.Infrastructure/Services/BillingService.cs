using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Auth;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Where a company's subscription stands on a day.</summary>
public sealed record PlanState(string State, DateOnly? CoveredUntil)
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public static PlanState Of(Subscription? s, Plan? plan, int graceDays, DateOnly today)
    {
        if (s == null || plan == null) return new PlanState("None", null);
        if (plan.MonthlyFee == 0 && plan.FeePerEmployee == 0) return new PlanState("Free", null);
        var covered = s.PaidThrough is { } paid && paid > s.TrialEndsOn ? paid : s.TrialEndsOn;
        var state = today <= covered ? s.PaidThrough == null ? "Trial" : "Active" : today <= covered.AddDays(graceDays) ? "Grace" : "Lapsed";
        return new PlanState(state, covered);
    }
}

public sealed class PlanGate : IPlanGate
{
    private readonly PayrollDbContext _db;
    public PlanGate(PayrollDbContext db) => _db = db;

    private async Task<(Subscription? Subscription, Plan? Plan, int Grace)> LoadAsync(Guid company, CancellationToken ct)
    {
        var s = await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.ClientId == company, ct);
        var plan = s == null ? null : await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == s.PlanId, ct);
        var settings = await _db.PlatformSettings.AsNoTracking().FirstOrDefaultAsync(ct) ?? new PlatformSetting();
        return (s, plan, settings.GraceDays);
    }

    /// <summary>An unpaid subscription stops new payroll. Existing records stay readable and runs already started can finish.</summary>
    public async Task EnsureCanStartPayrollAsync(Guid company, CancellationToken ct)
    {
        var (s, plan, grace) = await LoadAsync(company, ct);
        if (PlanState.Of(s, plan, grace, PlanState.Today).State == "Lapsed")
            throw new AppException("The subscription has run out. Pay the open invoice under Billing to start new payroll.", 402);
    }

    public async Task EnsureRoomForAsync(Guid company, int adding, CancellationToken ct)
    {
        var (_, plan, _) = await LoadAsync(company, ct);
        if (plan?.MaxEmployees is not { } max || adding <= 0) return;
        var today = PlanState.Today;
        var current = await _db.Employees.CountAsync(e => e.ClientId == company && (e.TerminationDate == null || e.TerminationDate >= today), ct);
        if (current + adding > max)
            throw new AppException($"The {plan.Name} plan allows {max} employees and {current} are employed. Ask for a larger plan.", 402);
    }
}

public sealed class BillingService : IBillingService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;
    private readonly IPaymentGateway _gateway;
    private readonly UserManager<ApplicationUser> _users;

    public BillingService(PayrollDbContext db, ICallerScope scope, ICompanyContext company, IAuditService audit, IPaymentGateway gateway,
        UserManager<ApplicationUser> users)
    {
        _db = db; _scope = scope; _company = company; _audit = audit; _gateway = gateway; _users = users;
    }

    /// <summary>Prices and payments belong to the platform operator, whatever permissions a role was given.</summary>
    private void RequirePlatform()
    {
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("Only the platform operator manages billing.");
    }

    private async Task<PlatformSetting> SettingRowAsync(CancellationToken ct) =>
        await _db.PlatformSettings.FirstOrDefaultAsync(ct) ?? new PlatformSetting();

    // ---- plans -------------------------------------------------------------------------------------------------
    public async Task<IReadOnlyList<PlanDto>> PlansAsync(CancellationToken ct)
    {
        RequirePlatform();
        var counts = await _db.Subscriptions.GroupBy(s => s.PlanId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return (await _db.Plans.AsNoTracking().ToListAsync(ct)).OrderBy(p => p.MonthlyFee).ThenBy(p => p.Name)
            .Select(p => ToDto(p, counts.GetValueOrDefault(p.Id))).ToList();
    }

    private static PlanDto ToDto(Plan p, int companies) =>
        new(p.Id, p.Name, p.Description, p.Currency, p.MonthlyFee, p.FeePerEmployee, p.MaxEmployees, p.IsPublic, p.IsActive, companies);

    public async Task<PlanDto> SavePlanAsync(Guid? id, SavePlanRequest r, CancellationToken ct)
    {
        RequirePlatform();
        var plan = id == null ? new Plan() : await _db.Plans.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw AppException.NotFound("Plan");
        var name = Guard.Required(r.Name, "Name", 100);
        if (await _db.Plans.AnyAsync(p => p.Id != plan.Id && p.Name == name, ct)) throw AppException.Conflict("A plan with this name already exists.");
        var currency = (r.Currency ?? "").Trim().ToUpperInvariant();
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) throw new AppException("The currency is a three-letter code.");
        static bool Fee(decimal v) => v >= 0 && v <= 1_000_000 && decimal.Round(v, 2) == v;
        if (!Fee(r.MonthlyFee) || !Fee(r.FeePerEmployee)) throw new AppException("Fees are zero or more, with at most two decimals.");
        if (r.MaxEmployees is < 1 or > 1_000_000) throw new AppException("The employee limit is at least 1, or empty for none.");
        plan.Name = name; plan.Description = Guard.Optional(r.Description, "Description", 300); plan.Currency = currency; plan.MonthlyFee = r.MonthlyFee;
        plan.FeePerEmployee = r.FeePerEmployee; plan.MaxEmployees = r.MaxEmployees; plan.IsPublic = r.IsPublic; plan.IsActive = r.IsActive;
        if (id == null) _db.Plans.Add(plan);
        _audit.Add("plan.saved", $"{name}: {currency} {r.MonthlyFee:0.00} + {r.FeePerEmployee:0.00} per employee", null);
        await _db.SaveChangesAsync(ct);
        return ToDto(plan, await _db.Subscriptions.CountAsync(s => s.PlanId == plan.Id, ct));
    }

    public async Task DeletePlanAsync(Guid id, CancellationToken ct)
    {
        RequirePlatform();
        var plan = await _db.Plans.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw AppException.NotFound("Plan");
        if (await _db.Subscriptions.AnyAsync(s => s.PlanId == id, ct)) throw AppException.Conflict("Companies are on this plan. Make it inactive instead.");
        _db.Plans.Remove(plan);
        _audit.Add("plan.deleted", plan.Name, null);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<PlatformSettingsDto> SettingsAsync(CancellationToken ct)
    {
        RequirePlatform();
        var s = await SettingRowAsync(ct);
        return new PlatformSettingsDto(s.SignUpEnabled, s.TrialDays, s.GraceDays);
    }

    public async Task<PlatformSettingsDto> SaveSettingsAsync(PlatformSettingsDto r, CancellationToken ct)
    {
        RequirePlatform();
        if (r.TrialDays is < 0 or > 365 || r.GraceDays is < 0 or > 365) throw new AppException("Days lie between 0 and 365.");
        var row = await _db.PlatformSettings.FirstOrDefaultAsync(ct);
        if (row == null) _db.PlatformSettings.Add(row = new PlatformSetting());
        row.SignUpEnabled = r.SignUpEnabled; row.TrialDays = r.TrialDays; row.GraceDays = r.GraceDays;
        _audit.Add("platform.settings", $"sign-up {(r.SignUpEnabled ? "open" : "closed")}, trial {r.TrialDays}, grace {r.GraceDays}", null);
        await _db.SaveChangesAsync(ct);
        return r;
    }

    // ---- subscriptions -----------------------------------------------------------------------------------------
    private async Task<List<SubscriptionDto>> DescribeAsync(Guid? only, CancellationToken ct)
    {
        var today = PlanState.Today;
        var grace = (await SettingRowAsync(ct)).GraceDays;
        var clients = await _db.Clients.AsNoTracking().Where(c => only == null || c.Id == only).OrderBy(c => c.Name).ToListAsync(ct);
        var subscriptions = await _db.Subscriptions.AsNoTracking().Where(s => only == null || s.ClientId == only).ToDictionaryAsync(s => s.ClientId, ct);
        var plans = await _db.Plans.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var staff = await _db.Employees.AsNoTracking()
            .Where(e => (only == null || e.ClientId == only) && (e.TerminationDate == null || e.TerminationDate >= today))
            .GroupBy(e => e.ClientId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return clients.Select(c =>
        {
            var s = subscriptions.GetValueOrDefault(c.Id);
            var plan = s == null ? null : plans.GetValueOrDefault(s.PlanId);
            var state = PlanState.Of(s, plan, grace, today);
            var employees = staff.GetValueOrDefault(c.Id);
            return new SubscriptionDto(c.Id, c.Name, plan?.Id, plan?.Name, state.State, s?.TrialEndsOn, s?.PaidThrough, state.CoveredUntil, employees,
                plan?.MaxEmployees, plan?.Currency, plan == null ? 0 : plan.MonthlyFee + plan.FeePerEmployee * employees);
        }).ToList();
    }

    public async Task<IReadOnlyList<SubscriptionDto>> SubscriptionsAsync(CancellationToken ct)
    {
        RequirePlatform();
        return await DescribeAsync(null, ct);
    }

    public async Task<SubscriptionDto> SaveSubscriptionAsync(Guid clientId, SaveSubscriptionRequest r, CancellationToken ct)
    {
        RequirePlatform();
        var client = await _db.Clients.AsNoTracking().FirstOrDefaultAsync(c => c.Id == clientId, ct) ?? throw AppException.NotFound("Company");
        var row = await _db.Subscriptions.FirstOrDefaultAsync(s => s.ClientId == clientId, ct);
        if (r.PlanId == null)
        {
            if (row != null) _db.Subscriptions.Remove(row);
            _audit.Add("subscription.removed", client.Name, clientId);
        }
        else
        {
            var plan = await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PlanId, ct) ?? throw AppException.NotFound("Plan");
            if (row == null) _db.Subscriptions.Add(row = new Subscription { ClientId = clientId, TrialEndsOn = PlanState.Today.AddDays((await SettingRowAsync(ct)).TrialDays) });
            row.PlanId = plan.Id;
            if (r.TrialEndsOn is { } trial) row.TrialEndsOn = trial;
            row.PaidThrough = r.PaidThrough;
            _audit.Add("subscription.saved", $"{client.Name}: {plan.Name}, trial to {row.TrialEndsOn:yyyy-MM-dd}, paid to {row.PaidThrough:yyyy-MM-dd}", clientId);
        }
        await _db.SaveChangesAsync(ct);
        return (await DescribeAsync(clientId, ct))[0];
    }

    // ---- invoices ----------------------------------------------------------------------------------------------
    private async Task<List<InvoiceDto>> InvoiceListAsync(Guid? company, Guid? only, CancellationToken ct)
    {
        var rows = await _db.Invoices.AsNoTracking().Where(i => (company == null || i.ClientId == company) && (only == null || i.Id == only))
            .OrderByDescending(i => i.CreatedAt).Take(1000).ToListAsync(ct);
        var names = await _db.Clients.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        return rows.Select(i => new InvoiceDto(i.Id, i.ClientId, names.GetValueOrDefault(i.ClientId, ""), i.Number, i.PlanName, i.PeriodStart, i.PeriodEnd,
            i.Employees, i.Currency, i.Amount, i.Status.ToString(), i.CreatedAt, i.PaidAt, i.PaymentMethod, i.PaymentReference, i.PollUrl != null)).ToList();
    }

    private async Task<InvoiceDto> OneAsync(Guid id, CancellationToken ct) => (await InvoiceListAsync(null, id, ct))[0];

    public async Task<IReadOnlyList<InvoiceDto>> InvoicesAsync(CancellationToken ct)
    {
        RequirePlatform();
        return await InvoiceListAsync(null, null, ct);
    }

    private async Task SettleAsync(Invoice invoice, string method, string? reference, CancellationToken ct)
    {
        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = DateTime.UtcNow;
        invoice.PaymentMethod = method;
        invoice.PaymentReference = reference;
        var s = await _db.Subscriptions.FirstOrDefaultAsync(x => x.ClientId == invoice.ClientId, ct);
        if (s != null && (s.PaidThrough == null || s.PaidThrough < invoice.PeriodEnd)) s.PaidThrough = invoice.PeriodEnd;
        _audit.Add("invoice.paid", $"{invoice.Number} {invoice.Currency} {invoice.Amount:0.00} by {method}", invoice.ClientId);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<InvoiceDto> MarkPaidAsync(Guid id, MarkPaidRequest r, CancellationToken ct)
    {
        RequirePlatform();
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw AppException.NotFound("Invoice");
        if (invoice.Status != InvoiceStatus.Open) throw AppException.Conflict("Only an open invoice can be marked as paid.");
        await SettleAsync(invoice, Guard.Required(r.Method, "How it was paid", 50), Guard.Optional(r.Reference, "Reference", 100), ct);
        return await OneAsync(id, ct);
    }

    public async Task<InvoiceDto> VoidAsync(Guid id, CancellationToken ct)
    {
        RequirePlatform();
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw AppException.NotFound("Invoice");
        if (invoice.Status != InvoiceStatus.Open) throw AppException.Conflict("Only an open invoice can be cancelled.");
        invoice.Status = InvoiceStatus.Void;
        _audit.Add("invoice.cancelled", invoice.Number, invoice.ClientId);
        await _db.SaveChangesAsync(ct);
        return await OneAsync(id, ct);
    }

    // ---- the company's own billing -----------------------------------------------------------------------------
    public async Task<BillingDto> MineAsync(CancellationToken ct)
    {
        var company = _company.Require();
        return new BillingDto((await DescribeAsync(company, ct))[0], await InvoiceListAsync(company, null, ct), _gateway.IsConfigured);
    }

    /// <summary>The invoice for the next month: the open one if there is one.</summary>
    public async Task<InvoiceDto> RaiseAsync(CancellationToken ct)
    {
        var company = _company.Require();
        var open = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.ClientId == company && i.Status == InvoiceStatus.Open, ct);
        if (open != null) return await OneAsync(open.Id, ct);
        var s = await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.ClientId == company, ct) ?? throw new AppException("This company has no subscription.");
        var plan = await _db.Plans.AsNoTracking().FirstAsync(p => p.Id == s.PlanId, ct);
        var today = PlanState.Today;
        var state = PlanState.Of(s, plan, (await SettingRowAsync(ct)).GraceDays, today);
        if (state.State == "Free") throw new AppException("This plan is free.");
        // only one month ahead may be bought at a time
        if (state.CoveredUntil > today.AddMonths(1)) throw new AppException($"Everything is paid until {state.CoveredUntil:yyyy-MM-dd}.");
        var start = state.State == "Lapsed" ? today : state.CoveredUntil!.Value.AddDays(1);
        var employees = (await DescribeAsync(company, ct))[0].Employees;
        var amount = decimal.Round(plan.MonthlyFee + plan.FeePerEmployee * employees, 2, MidpointRounding.AwayFromZero);
        if (amount <= 0) throw new AppException("There is nothing to pay yet.");
        var invoice = new Invoice
        {
            ClientId = company, PlanName = plan.Name,
            PeriodStart = start, PeriodEnd = start.AddMonths(1).AddDays(-1), Employees = employees, Currency = plan.Currency, Amount = amount,
        };
        _db.Invoices.Add(invoice);
        _audit.Add("invoice.raised", $"{invoice.Number} {invoice.Currency} {invoice.Amount:0.00}", company);
        await _db.SaveChangesAsync(ct);
        return await OneAsync(invoice.Id, ct);
    }

    private async Task<Invoice> MyInvoiceAsync(Guid id, CancellationToken ct)
    {
        var company = _company.Require();
        return await _db.Invoices.FirstOrDefaultAsync(i => i.Id == id && i.ClientId == company, ct) ?? throw AppException.NotFound("Invoice");
    }

    /// <summary>Asks the gateway about the latest attempt and settles the invoice when it was paid in full.</summary>
    private async Task<bool> ConfirmAsync(Invoice invoice, CancellationToken ct)
    {
        if (invoice.Status == InvoiceStatus.Paid) return true;
        if (invoice.PollUrl == null) return false;
        var status = await _gateway.PollAsync(invoice.PollUrl, ct);
        if (status is not { IsPaid: true } || status.Reference != invoice.Number || status.Amount < invoice.Amount) return false;
        await SettleAsync(invoice, "Paynow", status.GatewayReference, ct);
        return true;
    }

    public async Task<PaymentStart> PayAsync(Guid id, CancellationToken ct)
    {
        var invoice = await MyInvoiceAsync(id, ct);
        if (invoice.Status != InvoiceStatus.Open) throw AppException.Conflict("This invoice is not open.");
        if (!_gateway.IsConfigured) throw new AppException("Online payment is not set up. Pay the platform operator directly.");
        // an earlier attempt may have gone through: never ask for the money twice
        if (await ConfirmAsync(invoice, ct)) return new PaymentStart(null, await OneAsync(id, ct));
        var user = await _users.FindByIdAsync(_scope.UserId ?? "");
        var start = await _gateway.StartAsync(invoice.Number, invoice.Amount, user?.Email ?? "", $"{invoice.PlanName} {invoice.PeriodStart:yyyy-MM-dd}", ct);
        if (!start.Ok) throw new AppException(start.Error ?? "The payment could not be started.", 502);
        invoice.PollUrl = start.PollUrl;
        _audit.Add("invoice.payment-started", invoice.Number, invoice.ClientId);
        await _db.SaveChangesAsync(ct);
        return new PaymentStart(start.RedirectUrl, await OneAsync(id, ct));
    }

    public async Task<InvoiceDto> CheckAsync(Guid id, CancellationToken ct)
    {
        await ConfirmAsync(await MyInvoiceAsync(id, ct), ct);
        return await OneAsync(id, ct);
    }

    /// <summary>The gateway's notice is only a prompt: the payment is confirmed by asking the gateway at the address stored earlier.</summary>
    public async Task<bool> GatewayResultAsync(IReadOnlyList<KeyValuePair<string, string>> fields, CancellationToken ct)
    {
        var notice = _gateway.Read(fields);
        if (notice?.Reference == null) return false;
        var invoice = await _db.Invoices.FirstOrDefaultAsync(i => i.Number == notice.Reference, ct);
        return invoice != null && await ConfirmAsync(invoice, ct);
    }

    // ---- signing up --------------------------------------------------------------------------------------------
    public async Task<SignUpOptions> SignUpOptionsAsync(CancellationToken ct)
    {
        var settings = await SettingRowAsync(ct);
        var plans = !settings.SignUpEnabled ? new List<PublicPlan>()
            : (await _db.Plans.AsNoTracking().Where(p => p.IsActive && p.IsPublic).ToListAsync(ct)).OrderBy(p => p.MonthlyFee).ThenBy(p => p.Name)
                .Select(p => new PublicPlan(p.Id, p.Name, p.Description, p.Currency, p.MonthlyFee, p.FeePerEmployee, p.MaxEmployees)).ToList();
        return new SignUpOptions(plans.Count > 0, settings.TrialDays, plans);
    }

    public async Task SignUpAsync(SignUpRequest r, CancellationToken ct)
    {
        var settings = await SettingRowAsync(ct);
        if (!settings.SignUpEnabled) throw AppException.Forbidden("Sign-up is closed.");
        var plan = await _db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PlanId && p.IsActive && p.IsPublic, ct) ?? throw new AppException("Choose a plan.");
        var client = new Client { Name = Guard.Required(r.CompanyName, "Company name", 200), Phone = Guard.Optional(r.Phone, "Phone", 50) };
        var admin = UserService.NewUser(r.Email, r.Name, r.Surname, client.Id);
        admin.PhoneNumber = client.Phone;
        admin.MustChangePassword = false;   // the person chose it
        client.Email = admin.Email;
        if (await _db.Clients.AnyAsync(c => c.Name == client.Name, ct)) throw AppException.Conflict("A company with this name is already registered.");

        // nobody is signed in, so the new company's own rows are written with the system's reach
        using var _ = _db.ActAsSystem();
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        _db.Clients.Add(client);
        await _db.SaveChangesAsync(ct);
        (await _users.CreateAsync(admin, r.Password ?? "")).ThrowIfFailed();
        (await _users.AddToRoleAsync(admin, DatabaseSeeder.ClientAdmin)).ThrowIfFailed();
        await CompanyDefaults.AddMissingAsync(_db, client.Id, ct);
        _db.Subscriptions.Add(new Subscription { ClientId = client.Id, PlanId = plan.Id, TrialEndsOn = PlanState.Today.AddDays(settings.TrialDays) });
        _audit.Add("company.signed-up", $"{client.Name}; administrator {admin.Email}; {plan.Name}", client.Id, admin.Id, admin.Email);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

/// <summary>Lets a user work in further companies. Only the platform operator hands this out, as it crosses companies.</summary>
public sealed class CompanyAccessService : ICompanyAccessService
{
    private readonly PayrollDbContext _db;
    private readonly ICallerScope _scope;
    private readonly IAuditService _audit;

    public CompanyAccessService(PayrollDbContext db, ICallerScope scope, IAuditService audit) { _db = db; _scope = scope; _audit = audit; }

    private async Task<ApplicationUser> FindAsync(string userId, CancellationToken ct)
    {
        if (!_scope.IsUnrestricted) throw AppException.Forbidden("Only the platform operator gives access to further companies.");
        return await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw AppException.NotFound("User");
    }

    public async Task<IReadOnlyList<Guid>> GetAsync(string userId, CancellationToken ct)
    {
        await FindAsync(userId, ct);
        return await _db.UserCompanies.Where(x => x.UserId == userId).Select(x => x.ClientId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> SetAsync(string userId, IReadOnlyList<Guid> companies, CancellationToken ct)
    {
        var user = await FindAsync(userId, ct);
        if (user.ClientId == null) throw new AppException("A platform operator already reaches every company.");
        var wanted = (companies ?? Array.Empty<Guid>()).Where(c => c != user.ClientId).Distinct().ToList();
        if (await _db.Clients.CountAsync(c => wanted.Contains(c.Id), ct) != wanted.Count) throw AppException.NotFound("Company");
        var held = await _db.UserCompanies.Where(x => x.UserId == userId).ToListAsync(ct);
        foreach (var gone in held.Where(x => !wanted.Contains(x.ClientId)))
        {
            _db.UserCompanies.Remove(gone);
            _audit.Add("access.company-removed", user.Email, gone.ClientId);
        }
        foreach (var added in wanted.Where(c => held.All(x => x.ClientId != c)))
        {
            _db.UserCompanies.Add(new UserCompany { UserId = userId, ClientId = added });
            _audit.Add("access.company-given", user.Email, added);   // shows in that company's audit log
        }
        await _db.SaveChangesAsync(ct);
        return wanted;
    }
}
