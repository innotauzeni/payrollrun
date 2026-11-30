using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Brings a company's history over from its earlier system: pay so far this year, leave balances and loans.</summary>
public sealed class MigrationService : IMigrationService
{
    private const string PaySheet = "PayToDate";
    private const string LeaveSheet = "Leave";
    private const string LoanSheet = "Loans";
    private const string LeaveReason = "Opening balance";
    private const int MaxErrors = 200;

    private static readonly string[] PayColumns =
        { "EmployeeNumber", "Year", "ThroughMonth", "Currency", "Gross", "Benefits", "Taxable", "NssaEmployee", "PAYE", "AidsLevy", "BonusExempt", "PensionDeducted" };
    private static readonly string[] LeaveColumns = { "EmployeeNumber", "LeaveType", "Days", "AsAtDate" };
    private static readonly string[] LoanColumns = { "EmployeeNumber", "Name", "Currency", "Balance", "Instalment", "FirstDeduction" };

    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly IAuditService _audit;

    public MigrationService(PayrollDbContext db, ICompanyContext company, IAuditService audit) { _db = db; _company = company; _audit = audit; }

    /// <summary>The company's data the rules below are checked against.</summary>
    private sealed record Books(Guid Company, Dictionary<Guid, Employee> People, HashSet<string> Currencies, string BaseCurrency,
        List<OpeningFigure> Figures, ILookup<Guid, DateOnly> Released);

    private async Task<Books> LoadAsync(CancellationToken ct)
    {
        var company = _company.Require();
        var rules = await _db.TaxRuleSets.AsNoTracking().OrderByDescending(r => r.IsApproved).ThenByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync(ct);
        // the pay dates each employee has already been paid on by this system
        var released = await (from s in _db.Payslips.AsNoTracking()
                              join r in _db.PayrollRuns on s.RunId equals r.Id
                              join p in _db.PayPeriods on r.PayPeriodId equals p.Id
                              where s.ClientId == company && (r.Status == RunStatus.Approved || r.Status == RunStatus.Closed)
                              select new { s.EmployeeId, p.PayDate }).ToListAsync(ct);
        return new Books(company,
            await _db.Employees.AsNoTracking().Where(e => e.ClientId == company).ToDictionaryAsync(e => e.Id, ct),
            (await _db.Currencies.AsNoTracking().Where(c => c.ClientId == company && c.IsActive).Select(c => c.Code).ToListAsync(ct)).ToHashSet(),
            rules == null ? "USD" : RulesJson.Read(rules.RulesJson).BaseCurrency,
            await _db.OpeningFigures.Where(o => o.ClientId == company).ToListAsync(ct),
            released.ToLookup(x => x.EmployeeId, x => x.PayDate));
    }

    private static OpeningDto ToDto(OpeningFigure o, Employee e) => new(o.Id, o.EmployeeId, e.EmployeeNumber, $"{e.Surname}, {e.FirstName}", o.Year,
        o.ThroughMonth, o.Currency, o.Gross, o.Benefits, o.Taxable, o.NssaEmployee, o.Paye, o.AidsLevy, o.BonusExempt, o.PensionDeducted);

    /// <summary>Checks one row and writes it into the figure. Field names match the import columns.</summary>
    private static void Apply(OpeningFigure o, SaveOpeningRequest r, Books books)
    {
        if (!books.People.ContainsKey(r.EmployeeId)) throw AppException.NotFound("Employee");
        if (r.Year is < 2000 or > 2100) throw new RuleException("Year", "Enter the tax year.");
        if (r.ThroughMonth is < 1 or > 12) throw new RuleException("ThroughMonth", "The last month covered is 1 to 12.");
        var currency = (r.Currency ?? "").Trim().ToUpperInvariant();
        if (!books.Currencies.Contains(currency)) throw new RuleException("Currency", "Choose an active currency of the company.");
        void Money(string field, decimal v)
        {
            if (v < 0 || v > 1_000_000_000_000m || decimal.Round(v, 2) != v) throw new RuleException(field, $"{field} is zero or more, with at most two decimals.");
        }
        Money("Gross", r.Gross); Money("Benefits", r.Benefits); Money("Taxable", r.Taxable); Money("NssaEmployee", r.NssaEmployee);
        Money("PAYE", r.Paye); Money("AidsLevy", r.AidsLevy); Money("BonusExempt", r.BonusExempt); Money("PensionDeducted", r.PensionDeducted);
        if (r.Paye + r.AidsLevy > r.Gross + r.Benefits) throw new RuleException("PAYE", "The tax is larger than the pay.");
        if (currency != books.BaseCurrency && (r.BonusExempt != 0 || r.PensionDeducted != 0))
            throw new RuleException("BonusExempt", $"Enter the bonus exemption and pension used on the {books.BaseCurrency} row, in {books.BaseCurrency}.");
        if (books.Released[r.EmployeeId].Any(d => d.Year == r.Year && d.Month <= r.ThroughMonth))
            throw new RuleException("ThroughMonth", "This system has already paid the employee in one of those months, so the pay would be counted twice.");
        if (books.Figures.Any(x => x.Id != o.Id && x.EmployeeId == r.EmployeeId && x.Year == r.Year && x.Currency == currency))
            throw new RuleException("Currency", $"There are already figures for this employee for {r.Year} in {currency}.");
        o.EmployeeId = r.EmployeeId; o.Year = r.Year; o.ThroughMonth = r.ThroughMonth; o.Currency = currency;
        o.Gross = r.Gross; o.Benefits = r.Benefits; o.Taxable = r.Taxable; o.NssaEmployee = r.NssaEmployee; o.Paye = r.Paye; o.AidsLevy = r.AidsLevy;
        o.BonusExempt = r.BonusExempt; o.PensionDeducted = r.PensionDeducted;
    }

    /// <summary>Unreleased runs of the year were calculated without these figures, so they must be calculated again.</summary>
    private async Task MarkStaleAsync(Guid company, IReadOnlyCollection<int> years, CancellationToken ct)
    {
        if (years.Count == 0) return;
        var runs = await (from r in _db.PayrollRuns
                          join p in _db.PayPeriods on r.PayPeriodId equals p.Id
                          where r.ClientId == company && (r.Status == RunStatus.Draft || r.Status == RunStatus.Submitted)
                          select new { Run = r, p.PayDate }).ToListAsync(ct);
        foreach (var x in runs.Where(x => years.Contains(x.PayDate.Year) && x.Run.CalculatedAt != null))
        {
            x.Run.CalculatedAt = null;
            x.Run.Version++;
        }
    }

    public async Task<IReadOnlyList<OpeningDto>> ListAsync(int year, CancellationToken ct)
    {
        var books = await LoadAsync(ct);
        return books.Figures.Where(o => o.Year == year).Select(o => ToDto(o, books.People[o.EmployeeId]))
            .OrderBy(o => o.EmployeeName).ThenBy(o => o.EmployeeNumber).ThenBy(o => o.Currency).ToList();
    }

    public async Task<OpeningDto> SaveAsync(Guid? id, SaveOpeningRequest request, CancellationToken ct)
    {
        var books = await LoadAsync(ct);
        var figure = id == null ? new OpeningFigure { ClientId = books.Company }
            : books.Figures.FirstOrDefault(o => o.Id == id) ?? throw AppException.NotFound("Opening figures");
        var years = new HashSet<int> { request.Year };
        if (id != null) years.Add(figure.Year);
        Apply(figure, request, books);
        if (id == null) _db.OpeningFigures.Add(figure);
        await MarkStaleAsync(books.Company, years, ct);
        var who = books.People[figure.EmployeeId];
        _audit.Add("opening.saved", $"{who.EmployeeNumber} {figure.Year} to month {figure.ThroughMonth}: {figure.Currency} {figure.Gross:0.00}, tax {figure.Paye + figure.AidsLevy:0.00}", books.Company);
        await _db.SaveChangesAsync(ct);
        return ToDto(figure, who);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var company = _company.Require();
        var figure = await _db.OpeningFigures.FirstOrDefaultAsync(o => o.Id == id && o.ClientId == company, ct) ?? throw AppException.NotFound("Opening figures");
        _db.OpeningFigures.Remove(figure);
        await MarkStaleAsync(company, new[] { figure.Year }, ct);
        _audit.Add("opening.deleted", $"{figure.Year} {figure.Currency} {figure.Gross:0.00}", company);
        await _db.SaveChangesAsync(ct);
    }

    // ---- the workbook ------------------------------------------------------------------------------------------
    public async Task<byte[]> TemplateAsync(CancellationToken ct)
    {
        var books = await LoadAsync(ct);
        var types = await _db.LeaveTypes.AsNoTracking().Where(t => t.ClientId == books.Company && t.IsActive).OrderBy(t => t.Code).ToListAsync(ct);
        using var book = new XLWorkbook();
        Sheets.Header(book.AddWorksheet(PaySheet), PayColumns);
        Sheets.Header(book.AddWorksheet(LeaveSheet), LeaveColumns);
        Sheets.Header(book.AddWorksheet(LoanSheet), LoanColumns);
        var help = book.AddWorksheet("Help");
        var lines = new List<string[]>
        {
            new[] { "Fill in only the sheets you need. The employees must already be in the system." },
            new[] { PaySheet, $"One row per employee and currency: totals paid from January to ThroughMonth. BonusExempt and PensionDeducted go on the {books.BaseCurrency} row only." },
            new[] { LeaveSheet, "Days is the balance the employee has on AsAtDate. Earlier balances are replaced." },
            new[] { LoanSheet, "Balance is what is still owed. Instalment is deducted each period from FirstDeduction." },
            new[] { "Dates", "yyyy-MM-dd" },
            new[] { "Currencies", string.Join(", ", books.Currencies.OrderBy(c => c)) },
        };
        lines.AddRange(types.Select(t => new[] { "LeaveType", t.Code, t.Name }));
        for (var row = 0; row < lines.Count; row++)
            for (var column = 0; column < lines[row].Length; column++) help.Cell(row + 1, column + 1).SetValue(lines[row][column]);
        help.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    public async Task<OpeningImportResult> ImportAsync(Stream file, bool checkOnly, CancellationToken ct)
    {
        var books = await LoadAsync(ct);
        var errors = new List<ImportError>();
        List<SheetRow> pay, leave, loans;
        try
        {
            using var book = new XLWorkbook(file);
            if (!new[] { PaySheet, LeaveSheet, LoanSheet }.Any(n => book.TryGetWorksheet(n, out _)))
                throw new AppException($"The workbook needs a sheet named {PaySheet}, {LeaveSheet} or {LoanSheet}.");
            pay = Sheets.Read(book, PaySheet, PayColumns, new[] { "EmployeeNumber", "Year", "ThroughMonth", "Currency", "Gross" }, errors);
            leave = Sheets.Read(book, LeaveSheet, LeaveColumns, LeaveColumns, errors);
            loans = Sheets.Read(book, LoanSheet, LoanColumns, LoanColumns, errors);
        }
        catch (AppException) { throw; }
        catch (Exception) { throw new AppException("The file could not be read. Upload an .xlsx workbook."); }

        var numbers = books.People.Values.ToDictionary(e => e.EmployeeNumber, e => e, StringComparer.OrdinalIgnoreCase);
        Employee Person(SheetRow row)
        {
            var number = row.Text("EmployeeNumber") ?? throw new RuleException("EmployeeNumber", "EmployeeNumber is required.");
            return numbers.GetValueOrDefault(number) ?? throw new RuleException("EmployeeNumber", $"There is no employee {number}.");
        }
        void Each(IEnumerable<SheetRow> rows, Action<SheetRow> handle)
        {
            foreach (var row in rows)
            {
                if (errors.Count >= MaxErrors) return;
                try { handle(row); }
                catch (AppException e) { errors.Add(new ImportError(row.Sheet, row.Number, e is RuleException r ? r.Field : "", e.Message)); }
            }
        }

        // pay to date: a row replaces earlier figures for the same employee, year and currency
        var years = new HashSet<int>();
        var added = new List<OpeningFigure>();
        var seen = new HashSet<(Guid, int, string)>();
        Each(pay, row =>
        {
            var e = Person(row);
            int Whole(string column) => row.Amount(column) is { } n && n == decimal.Truncate(n) && n is >= 0 and <= 3000
                ? (int)n : throw new RuleException(column, $"{column} is a whole number.");
            decimal Money(string column) => row.Amount(column) ?? 0;
            var request = new SaveOpeningRequest(e.Id, Whole("Year"), Whole("ThroughMonth"), row.Text("Currency") ?? "", Money("Gross"), Money("Benefits"),
                Money("Taxable"), Money("NssaEmployee"), Money("PAYE"), Money("AidsLevy"), Money("BonusExempt"), Money("PensionDeducted"));
            var currency = request.Currency.Trim().ToUpperInvariant();
            if (!seen.Add((e.Id, request.Year, currency))) throw new RuleException("EmployeeNumber", "This employee, year and currency appear twice.");
            var existing = books.Figures.FirstOrDefault(o => o.EmployeeId == e.Id && o.Year == request.Year && o.Currency == currency);
            var figure = existing ?? new OpeningFigure { ClientId = books.Company };
            Apply(figure, request, books);
            if (existing == null) { added.Add(figure); books.Figures.Add(figure); }
            years.Add(request.Year);
        });

        // leave: an adjustment that brings the balance on the date to the figure given
        var adjustments = new List<LeaveAdjustment>();
        var types = await _db.LeaveTypes.AsNoTracking().Where(t => t.ClientId == books.Company && t.IsActive).ToListAsync(ct);
        var balances = new Dictionary<DateOnly, List<LeaveBalanceDto>>();
        var leaveRows = new List<(SheetRow Row, Employee Person, LeaveType Type, decimal Days, DateOnly AsAt)>();
        var leaveSeen = new HashSet<(Guid, Guid)>();
        Each(leave, row =>
        {
            var e = Person(row);
            var code = row.Text("LeaveType") ?? "";
            var type = types.FirstOrDefault(t => t.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                ?? throw new RuleException("LeaveType", $"There is no leave type {code}.");
            var text = row.Text("Days") ?? throw new RuleException("Days", "Days is required.");
            var negative = text.StartsWith('-');
            if (!decimal.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out var days) || Math.Abs(days) > 1000 || decimal.Round(days, 2) != days)
                throw new RuleException("Days", $"'{text}' is not a number of days.");
            if (negative && !type.AllowNegative) throw new RuleException("Days", "This leave type cannot be negative.");
            var asAt = row.Date("AsAtDate") ?? throw new RuleException("AsAtDate", "AsAtDate is required.");
            if (asAt.Year is < 2000 or > 2100 || asAt < e.HireDate || asAt > e.TerminationDate) throw new RuleException("AsAtDate", "The date falls outside the employment.");
            if (!leaveSeen.Add((e.Id, type.Id))) throw new RuleException("EmployeeNumber", "This employee and leave type appear twice.");
            leaveRows.Add((row, e, type, days, asAt));
        });
        foreach (var x in leaveRows)
        {
            if (!balances.TryGetValue(x.AsAt, out var list))
                balances[x.AsAt] = list = await Ledgers.LeaveBalancesAsync(_db, books.Company, x.AsAt, null, ct);
            var now = list.FirstOrDefault(b => b.EmployeeId == x.Person.Id && b.LeaveTypeId == x.Type.Id)?.Balance ?? 0;
            if (x.Days != now)
                adjustments.Add(new LeaveAdjustment
                {
                    ClientId = books.Company, EmployeeId = x.Person.Id, LeaveTypeId = x.Type.Id, Date = x.AsAt, Days = x.Days - now, Reason = LeaveReason,
                });
        }

        // loans: what is still owed becomes a loan of its own
        var newLoans = new List<Loan>();
        var held = (await _db.Loans.AsNoTracking().Where(l => l.ClientId == books.Company).Select(l => new { l.EmployeeId, l.Name, l.Currency }).ToListAsync(ct))
            .Select(l => (l.EmployeeId, l.Name.ToUpperInvariant(), l.Currency)).ToHashSet();
        Each(loans, row =>
        {
            var e = Person(row);
            var name = row.Text("Name") ?? throw new RuleException("Name", "Name is required.");
            if (name.Length > 100) throw new RuleException("Name", "Name may be at most 100 characters.");
            var currency = (row.Text("Currency") ?? "").ToUpperInvariant();
            if (!books.Currencies.Contains(currency)) throw new RuleException("Currency", "Choose an active currency of the company.");
            decimal Money(string column) => row.Amount(column) is { } v && v > 0 && v <= 1_000_000_000m && decimal.Round(v, 2) == v
                ? v : throw new RuleException(column, $"{column} is above zero, with at most two decimals.");
            var balance = Money("Balance");
            var instalment = Money("Instalment");
            var first = row.Date("FirstDeduction") ?? throw new RuleException("FirstDeduction", "FirstDeduction is required.");
            if (!held.Add((e.Id, name.ToUpperInvariant(), currency))) throw new RuleException("Name", "The employee already has a loan with this name and currency.");
            newLoans.Add(new Loan
            {
                ClientId = books.Company, EmployeeId = e.Id, Name = name, Currency = currency, Principal = balance, TotalToRepay = balance,
                Instalment = instalment, IssuedOn = first, FirstDeduction = first,
            });
        });

        if (errors.Count == 0 && pay.Count + leave.Count + loans.Count == 0) errors.Add(new ImportError(PaySheet, 2, "", "The file has no rows to import."));
        var result = new OpeningImportResult(false, pay.Count, leave.Count, newLoans.Count, errors);
        if (errors.Count > 0 || checkOnly)
        {
            _db.ChangeTracker.Clear();   // nothing was meant to change
            return result;
        }

        _db.OpeningFigures.AddRange(added);
        _db.LeaveAdjustments.AddRange(adjustments);
        _db.Loans.AddRange(newLoans);
        await MarkStaleAsync(books.Company, years, ct);
        // loans change what a run deducts
        if (newLoans.Count > 0)
            foreach (var run in await _db.PayrollRuns.Where(r => r.ClientId == books.Company && (r.Status == RunStatus.Draft || r.Status == RunStatus.Submitted) && r.CalculatedAt != null).ToListAsync(ct))
            {
                run.CalculatedAt = null;
                run.Version++;
            }
        _audit.Add("opening.imported", $"{pay.Count} pay rows, {leave.Count} leave balances, {newLoans.Count} loans", books.Company);
        await _db.SaveChangesAsync(ct);   // one transaction
        return result with { Imported = true };
    }
}
