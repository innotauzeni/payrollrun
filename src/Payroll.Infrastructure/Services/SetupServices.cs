using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Engine;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>What every company starts with.</summary>
public static class CompanyDefaults
{
    public const string BasicCode = "BASIC";

    public static async Task AddMissingAsync(PayrollDbContext db, Guid clientId, CancellationToken ct)
    {
        var numbered = await db.DocumentSequences.Where(s => s.ClientId == clientId).Select(s => s.Type).ToListAsync(ct);
        db.DocumentSequences.AddRange(DocumentTypes.Company.Where(d => !numbered.Contains(d.Type)).Select(d => Numbering.New(clientId, d)));

        if (!await db.Currencies.AnyAsync(c => c.ClientId == clientId, ct))
            db.Currencies.AddRange(
                new Currency { ClientId = clientId, Code = "USD", Name = "United States dollar", IsBase = true },
                new Currency { ClientId = clientId, Code = "ZWG", Name = "Zimbabwe Gold" });
        if (!await db.TransactionCodes.AnyAsync(c => c.ClientId == clientId && c.Code == BasicCode, ct))
            db.TransactionCodes.Add(new TransactionCode
            {
                ClientId = clientId, Code = BasicCode, Name = "Basic salary", Type = CodeType.Earning, Method = CalcMethod.FixedAmount,
                Taxable = true, Pensionable = true, NssaApplicable = true, LevyApplicable = true, Prorated = true, IsSystem = true,
            });
    }
}

public sealed class SetupService : ISetupService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public SetupService(PayrollDbContext db, ICompanyContext company, IAuditService audit) { _db = db; _company = company; _audit = audit; }

    /// <summary>The chosen company's rows. The explicit filter matters for platform operators, who are not limited by the context.</summary>
    private IQueryable<T> Of<T>() where T : class, ITenantOwned
    {
        var id = _company.Require();
        return _db.Set<T>().Where(x => x.ClientId == id);
    }

    private async Task SaveAsync(string action, string details, CancellationToken ct)
    {
        _audit.Add(action, details, _company.Require());
        await _db.SaveChangesAsync(ct);
    }

    // ---- registration numbers ----------------------------------------------------------------------------------
    public async Task<CompanySettingsDto> GetSettingsAsync(CancellationToken ct)
    {
        var s = await Of<CompanySettings>().AsNoTracking().FirstOrDefaultAsync(ct);
        return new CompanySettingsDto(s?.TaxNumber, s?.NssaNumber, s?.ZimdefNumber, s?.NecNumber, s?.ApwcsPercent ?? 0, s?.ExemptFromZimdef ?? false,
            s?.ExemptFromStandardsLevy ?? false);
    }

    public async Task<CompanySettingsDto> SaveSettingsAsync(CompanySettingsDto r, CancellationToken ct)
    {
        var s = await Of<CompanySettings>().FirstOrDefaultAsync(ct);
        if (s == null) _db.CompanySettings.Add(s = new CompanySettings { ClientId = _company.Require() });
        s.TaxNumber = Guard.Optional(r.TaxNumber, "Tax number", 50);
        s.NssaNumber = Guard.Optional(r.NssaNumber, "NSSA number", 50);
        s.ZimdefNumber = Guard.Optional(r.ZimdefNumber, "ZIMDEF number", 50);
        s.NecNumber = Guard.Optional(r.NecNumber, "NEC number", 50);
        if (r.ApwcsPercent is < 0 or > 100 || decimal.Round(r.ApwcsPercent, 4) != r.ApwcsPercent)
            throw new AppException("The accident insurance rate lies between 0 and 100, with at most four decimals.");
        s.ApwcsPercent = r.ApwcsPercent;
        s.ExemptFromZimdef = r.ExemptFromZimdef;
        s.ExemptFromStandardsLevy = r.ExemptFromStandardsLevy;
        await SaveAsync("setup.company-saved", $"Registration numbers and levies: APWCS {s.ApwcsPercent}%, ZIMDEF {(s.ExemptFromZimdef ? "exempt" : "charged")}", ct);
        return await GetSettingsAsync(ct);
    }

    // ---- short lists -------------------------------------------------------------------------------------------
    public Task<IReadOnlyList<LookupDto>> ListLookupsAsync(LookupKind kind, CancellationToken ct) => kind switch
    {
        LookupKind.Departments => ListAsync<Department>(ct),
        LookupKind.CostCentres => ListAsync<CostCentre>(ct),
        LookupKind.Grades => ListAsync<Grade>(ct),
        LookupKind.JobTitles => ListAsync<JobTitle>(ct),
        LookupKind.LabourBodies => ListAsync<LabourBody>(ct),
        LookupKind.Banks => ListAsync<Bank>(ct),
        _ => throw AppException.NotFound("List"),
    };

    public Task<LookupDto> SaveLookupAsync(LookupKind kind, Guid? id, SaveLookupRequest r, CancellationToken ct) => kind switch
    {
        LookupKind.Departments => SaveAsync<Department>(id, r, ct),
        LookupKind.CostCentres => SaveAsync<CostCentre>(id, r, ct),
        LookupKind.Grades => SaveAsync<Grade>(id, r, ct),
        LookupKind.JobTitles => SaveAsync<JobTitle>(id, r, ct),
        LookupKind.LabourBodies => SaveAsync<LabourBody>(id, r, ct),
        LookupKind.Banks => SaveAsync<Bank>(id, r, ct),
        _ => throw AppException.NotFound("List"),
    };

    private async Task<IReadOnlyList<LookupDto>> ListAsync<T>(CancellationToken ct) where T : CodedItem =>
        (await Of<T>().AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)).Select(x => new LookupDto(x.Id, x.Code, x.Name, x.IsActive)).ToList();

    private async Task<LookupDto> SaveAsync<T>(Guid? id, SaveLookupRequest r, CancellationToken ct) where T : CodedItem, new()
    {
        var item = await FindOrNewAsync<T>(id, ct);
        await ApplyCodeAsync(item, r.Code, r.Name, ct);
        item.IsActive = r.IsActive;
        await SaveAsync("setup.list-saved", $"{typeof(T).Name} {item.Code}", ct);
        return new LookupDto(item.Id, item.Code, item.Name, item.IsActive);
    }

    private async Task<T> FindOrNewAsync<T>(Guid? id, CancellationToken ct) where T : CodedItem, new()
    {
        if (id == null)
        {
            var added = new T { ClientId = _company.Require() };
            _db.Set<T>().Add(added);
            return added;
        }
        return await Of<T>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Item");
    }

    private async Task ApplyCodeAsync<T>(T item, string code, string name, CancellationToken ct) where T : CodedItem
    {
        var value = Guard.Required(code, "Code", 20).ToUpperInvariant();
        if (await Of<T>().AnyAsync(x => x.Id != item.Id && x.Code == value, ct)) throw AppException.Conflict($"The code {value} is already used.");
        item.Code = value;
        item.Name = Guard.Required(name, "Name", 200);
    }

    // ---- currencies and rates ----------------------------------------------------------------------------------
    private static CurrencyDto ToDto(Currency c) => new(c.Id, c.Code, c.Name, c.IsBase, c.IsActive);

    public async Task<IReadOnlyList<CurrencyDto>> ListCurrenciesAsync(CancellationToken ct) =>
        (await Of<Currency>().AsNoTracking().OrderByDescending(c => c.IsBase).ThenBy(c => c.Code).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<CurrencyDto> SaveCurrencyAsync(Guid? id, SaveCurrencyRequest r, CancellationToken ct)
    {
        var all = await Of<Currency>().ToListAsync(ct);
        var code = Guard.Required(r.Code, "Code", 3).ToUpperInvariant();
        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper)) throw new AppException("A currency code is three letters.");
        Currency currency;
        if (id == null)
        {
            if (all.Any(c => c.Code == code)) throw AppException.Conflict($"The currency {code} already exists.");
            _db.Currencies.Add(currency = new Currency { ClientId = _company.Require(), Code = code });
        }
        else
        {
            currency = all.FirstOrDefault(c => c.Id == id) ?? throw AppException.NotFound("Currency");
            if (currency.Code != code) throw new AppException("A currency code cannot be changed. Add a new currency instead.");
        }
        if (currency.IsBase && !r.IsBase) throw new AppException("Make another currency the base currency instead.");
        if (r.IsBase && !r.IsActive) throw new AppException("The base currency must be active.");
        if (r.IsBase && !currency.IsBase)
        {
            if (await Of<ExchangeRate>().AnyAsync(ct)) throw new AppException("Delete the exchange rates before changing the base currency: they are quoted against it.");
            foreach (var other in all) other.IsBase = false;
        }
        currency.Name = Guard.Required(r.Name, "Name", 100);
        currency.IsBase = r.IsBase;
        currency.IsActive = r.IsActive;
        await SaveAsync("setup.currency-saved", code, ct);
        return ToDto(currency);
    }

    private static ExchangeRateDto ToDto(ExchangeRate x) => new(x.Id, x.CurrencyCode, x.EffectiveDate, x.Rate);

    public async Task<IReadOnlyList<ExchangeRateDto>> ListRatesAsync(CancellationToken ct) =>
        (await Of<ExchangeRate>().AsNoTracking().OrderByDescending(x => x.EffectiveDate).ThenBy(x => x.CurrencyCode).Take(500).ToListAsync(ct))
        .Select(ToDto).ToList();

    /// <summary>One rate per currency per day; saving the same day again replaces it.</summary>
    public async Task<ExchangeRateDto> SaveRateAsync(SaveExchangeRateRequest r, CancellationToken ct)
    {
        var code = Guard.Required(r.CurrencyCode, "Currency", 3).ToUpperInvariant();
        var currency = await Of<Currency>().FirstOrDefaultAsync(c => c.Code == code, ct) ?? throw AppException.NotFound("Currency");
        if (currency.IsBase) throw new AppException("The base currency needs no exchange rate.");
        if (r.Rate <= 0 || r.Rate > 1_000_000_000m || decimal.Round(r.Rate, 6) != r.Rate)
            throw new AppException("The rate must be above zero, with at most six decimals.");
        if (r.EffectiveDate.Year is < 2000 or > 2100) throw new AppException("Enter the date the rate applies from.");
        var rate = await Of<ExchangeRate>().FirstOrDefaultAsync(x => x.CurrencyCode == code && x.EffectiveDate == r.EffectiveDate, ct);
        if (rate == null) _db.ExchangeRates.Add(rate = new ExchangeRate { ClientId = _company.Require(), CurrencyCode = code, EffectiveDate = r.EffectiveDate });
        rate.Rate = r.Rate;
        await SaveAsync("setup.rate-saved", $"{code} {r.EffectiveDate:yyyy-MM-dd} = {r.Rate}", ct);
        return ToDto(rate);
    }

    public async Task DeleteRateAsync(Guid id, CancellationToken ct)
    {
        var rate = await Of<ExchangeRate>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Exchange rate");
        _db.ExchangeRates.Remove(rate);
        await SaveAsync("setup.rate-deleted", $"{rate.CurrencyCode} {rate.EffectiveDate:yyyy-MM-dd} = {rate.Rate}", ct);
    }

    // ---- pay groups and periods --------------------------------------------------------------------------------
    private static PayGroupDto ToDto(PayGroup g) => new(g.Id, g.Code, g.Name, g.Frequency, g.AnchorDate, g.IsActive);
    private static PayPeriodDto ToDto(PayPeriod p) => new(p.Id, p.Year, p.Number, p.StartDate, p.EndDate, p.PayDate, p.Status);

    public async Task<IReadOnlyList<PayGroupDto>> ListPayGroupsAsync(CancellationToken ct) =>
        (await Of<PayGroup>().AsNoTracking().OrderBy(g => g.Code).ToListAsync(ct)).Select(ToDto).ToList();

    public async Task<PayGroupDto> SavePayGroupAsync(Guid? id, SavePayGroupRequest r, CancellationToken ct)
    {
        var group = await FindOrNewAsync<PayGroup>(id, ct);
        if (!Enum.IsDefined(r.Frequency)) throw new AppException("Choose how often the group is paid.");
        var needsAnchor = r.Frequency is PayFrequency.Weekly or PayFrequency.Fortnightly;
        var anchor = needsAnchor ? r.AnchorDate ?? throw new AppException("Enter the first day of any one pay period.") : (DateOnly?)null;
        if (id != null && (group.Frequency != r.Frequency || group.AnchorDate != anchor) && await Of<PayPeriod>().AnyAsync(p => p.PayGroupId == id, ct))
            throw new AppException("This group already has periods, so its calendar cannot change. Add a new pay group instead.");
        await ApplyCodeAsync(group, r.Code, r.Name, ct);
        group.Frequency = r.Frequency;
        group.AnchorDate = anchor;
        group.IsActive = r.IsActive;
        await SaveAsync("setup.pay-group-saved", group.Code, ct);
        return ToDto(group);
    }

    public async Task<IReadOnlyList<PayPeriodDto>> ListPeriodsAsync(Guid payGroupId, int year, CancellationToken ct) =>
        (await Of<PayPeriod>().AsNoTracking().Where(p => p.PayGroupId == payGroupId && p.Year == year).OrderBy(p => p.Number).ToListAsync(ct))
        .Select(ToDto).ToList();

    public async Task<IReadOnlyList<PayPeriodDto>> GeneratePeriodsAsync(Guid payGroupId, int year, CancellationToken ct)
    {
        if (year is < 2000 or > 2100) throw new AppException("Choose a year between 2000 and 2100.");
        var group = await Of<PayGroup>().FirstOrDefaultAsync(g => g.Id == payGroupId, ct) ?? throw AppException.NotFound("Pay group");
        if (await Of<PayPeriod>().AnyAsync(p => p.PayGroupId == payGroupId && p.Year == year, ct))
            throw AppException.Conflict($"The periods for {year} already exist.");
        _db.PayPeriods.AddRange(PeriodCalendar.For(group.Frequency, year, group.AnchorDate).Select(p => new PayPeriod
        {
            ClientId = group.ClientId, PayGroupId = group.Id, Year = year, Number = p.Number, StartDate = p.Start, EndDate = p.End, PayDate = p.End,
        }));
        await SaveAsync("setup.periods-generated", $"{group.Code} {year}", ct);
        return await ListPeriodsAsync(payGroupId, year, ct);
    }

    public async Task<PayPeriodDto> SetPayDateAsync(Guid periodId, DateOnly payDate, CancellationToken ct)
    {
        var period = await Of<PayPeriod>().FirstOrDefaultAsync(p => p.Id == periodId, ct) ?? throw AppException.NotFound("Pay period");
        if (period.Status != PeriodStatus.Open) throw new AppException("A closed period cannot change.");
        if (payDate < period.StartDate || payDate > period.EndDate.AddDays(62))
            throw new AppException("The pay date must fall between the start of the period and two months after its end.");
        period.PayDate = payDate;
        await SaveAsync("setup.pay-date-changed", $"{period.Year}/{period.Number}: {payDate:yyyy-MM-dd}", ct);
        return ToDto(period);
    }
}

public sealed class TransactionCodeService : ITransactionCodeService
{
    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public TransactionCodeService(PayrollDbContext db, ICompanyContext company, IAuditService audit) { _db = db; _company = company; _audit = audit; }

    internal static TransactionCodeDto ToDto(TransactionCode c) => new(c.Id, c.Code, c.Name, c.Type, c.Method, c.Taxable, c.Pensionable,
        c.NssaApplicable, c.LevyApplicable, c.Prorated, c.GlAccount, c.IsSystem, c.IsActive, c.TaxTreatment);

    public async Task<IReadOnlyList<TransactionCodeDto>> ListAsync(CancellationToken ct)
    {
        var company = _company.Require();
        return (await _db.TransactionCodes.AsNoTracking().Where(c => c.ClientId == company).OrderBy(c => c.Type).ThenBy(c => c.Code).ToListAsync(ct))
            .Select(ToDto).ToList();
    }

    public async Task<TransactionCodeDto> SaveAsync(Guid? id, SaveTransactionCodeRequest r, CancellationToken ct)
    {
        var company = _company.Require();
        TransactionCode code;
        if (id == null) _db.TransactionCodes.Add(code = new TransactionCode { ClientId = company });
        else code = await _db.TransactionCodes.FirstOrDefaultAsync(c => c.Id == id && c.ClientId == company, ct) ?? throw AppException.NotFound("Code");

        if (!Enum.IsDefined(r.Type) || !Enum.IsDefined(r.Method)) throw new AppException("Choose a type and a calculation method.");
        var value = Guard.Required(r.Code, "Code", 20).ToUpperInvariant();
        if (value is "LOAN" or "UNPAID" or "PAYE" or "AIDS" or "NSSA" or "NSSA-ER" or "APWCS" or "ZIMDEF" or "SDL")
            throw new AppException($"{value} is used by the calculation. Choose another code.");
        if (code.IsSystem && (value != code.Code || r.Type != code.Type || r.Method != code.Method || !r.IsActive))
            throw new AppException("A built-in code keeps its code, type and method, and stays active.");
        if (id != null && (r.Type != code.Type || r.Method != code.Method) && await _db.RecurringItems.AnyAsync(i => i.TransactionCodeId == id, ct))
            throw new AppException("Employees already use this code, so its type and method cannot change.");
        if (await _db.TransactionCodes.AnyAsync(c => c.ClientId == company && c.Id != code.Id && c.Code == value, ct))
            throw AppException.Conflict($"The code {value} is already used.");

        var expected = r.TaxTreatment switch
        {
            TaxTreatment.Bonus => CodeType.Earning,
            TaxTreatment.PensionContribution or TaxTreatment.MedicalContribution => CodeType.Deduction,
            _ => r.Type,
        };
        if (!Enum.IsDefined(r.TaxTreatment) || expected != r.Type)
            throw new AppException("A bonus is an earning; pension and medical contributions are deductions.");
        if (code.IsSystem && r.TaxTreatment != TaxTreatment.Normal) throw new AppException("A built-in code has no special tax treatment.");
        code.TaxTreatment = r.TaxTreatment;
        code.Code = value;
        code.Name = Guard.Required(r.Name, "Name", 200);
        code.Type = r.Type;
        code.Method = r.Method;
        code.Taxable = r.Taxable;
        code.Pensionable = r.Pensionable;
        code.NssaApplicable = r.NssaApplicable;
        code.LevyApplicable = r.LevyApplicable;
        code.Prorated = r.Prorated;
        code.GlAccount = Guard.Optional(r.GlAccount, "Ledger account", 50);
        code.IsActive = r.IsActive;
        _audit.Add("code.saved",
            $"{code.Code} {code.Type}/{code.Method}; taxable {code.Taxable}, pensionable {code.Pensionable}, NSSA {code.NssaApplicable}, levy {code.LevyApplicable}, {code.TaxTreatment}",
            company);
        await _db.SaveChangesAsync(ct);
        return ToDto(code);
    }
}
