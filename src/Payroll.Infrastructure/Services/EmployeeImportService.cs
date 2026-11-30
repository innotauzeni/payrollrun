using ClosedXML.Excel;
using Payroll.Application.Abstractions;
using Payroll.Application.Features;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Infrastructure.Services;

/// <summary>Imports new employees with their bank account and recurring items from one workbook. All rows are stored, or none.</summary>
public sealed class EmployeeImportService : IEmployeeImportService
{
    private const int MaxErrors = 200;
    private const string EmployeeSheet = "Employees";
    private const string ItemSheet = "RecurringItems";
    private const string BasicPrefix = "BasicSalary";

    private static readonly string[] EmployeeColumns =
    {
        "EmployeeNumber", "Title", "FirstName", "MiddleName", "Surname", "NationalId", "Gender", "DateOfBirth", "MaritalStatus", "Email", "Phone",
        "Address", "TaxNumber", "NssaNumber", "HireDate", "EmploymentType", "ContractEndDate", "PayGroup", "Branch", "Department", "CostCentre",
        "Grade", "JobTitle", "LabourBody", "PaymentMethod", "Bank", "BranchCode", "AccountName", "AccountNumber", "AccountCurrency",
    };
    private static readonly string[] RequiredColumns = { "FirstName", "Surname", "HireDate", "PayGroup" };
    private static readonly string[] ItemColumns = { "EmployeeNumber", "Code", "Currency", "Amount", "Rate", "StartDate", "EndDate" };

    private readonly PayrollDbContext _db;
    private readonly ICompanyContext _company;
    private readonly ICallerScope _scope;
    private readonly ISecretProtector _protector;
    private readonly IAuditService _audit;
    private readonly IPlanGate _plan;

    public EmployeeImportService(PayrollDbContext db, ICompanyContext company, ICallerScope scope, ISecretProtector protector, IAuditService audit, IPlanGate plan)
    {
        _db = db; _company = company; _scope = scope; _protector = protector; _audit = audit; _plan = plan;
    }

    // ---- template ----------------------------------------------------------------------------------------------
    public async Task<byte[]> TemplateAsync(CancellationToken ct)
    {
        var data = await CompanyData.LoadAsync(_db, _protector, _company.Require(), ct);
        using var book = new XLWorkbook();
        var salaries = data.Currencies.Where(c => c.IsActive).OrderByDescending(c => c.IsBase).Select(c => BasicPrefix + c.Code);
        Sheets.Header(book.AddWorksheet(EmployeeSheet), EmployeeColumns.Concat(salaries).ToArray());
        Sheets.Header(book.AddWorksheet(ItemSheet), ItemColumns);

        var help = book.AddWorksheet("Help");
        var row = 1;
        void Line(params string[] cells)
        {
            for (var i = 0; i < cells.Length; i++) help.Cell(row, i + 1).SetValue(cells[i]);
            row++;
        }
        Line("Required on the Employees sheet", string.Join(", ", RequiredColumns));
        Line("Dates", "yyyy-MM-dd, for example 2026-01-31");
        Line("Numbers", "A full stop for decimals, for example 1250.50");
        Line("Gender", string.Join(", ", Enum.GetNames<Gender>()));
        Line("MaritalStatus", string.Join(", ", Enum.GetNames<MaritalStatus>()));
        Line("EmploymentType", string.Join(", ", Enum.GetNames<EmploymentType>()) + " (blank = Permanent)");
        Line("PaymentMethod", string.Join(", ", Enum.GetNames<PaymentMethod>()) + " (blank with an account number = Bank)");
        Line("BasicSalary columns", "Fills the BASIC code from the hire date");
        Line("RecurringItems", "Amount for fixed codes, Rate for percentage and unit codes. EmployeeNumber may be new or already in the system.");
        row++;
        void Codes(string title, IEnumerable<CodedItem> items)
        {
            foreach (var item in items.Where(i => i.IsActive).OrderBy(i => i.Code)) Line(title, item.Code, item.Name);
        }
        Line("List", "Code", "Name");
        Codes("PayGroup", data.PayGroups);
        foreach (var b in data.Branches.Where(b => b.IsActive)) Line("Branch", b.Code, b.Name);
        Codes("Department", data.Departments);
        Codes("CostCentre", data.CostCentres);
        Codes("Grade", data.Grades);
        Codes("JobTitle", data.JobTitles);
        Codes("LabourBody", data.LabourBodies);
        Codes("Bank", data.Banks);
        Codes("Code", data.Codes);
        help.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    // ---- import ------------------------------------------------------------------------------------------------
    public async Task<ImportResult> ImportAsync(Stream file, bool checkOnly, bool createMissingLookups, CancellationToken ct)
    {
        var data = await CompanyData.LoadAsync(_db, _protector, _company.Require(), ct);
        var errors = new List<ImportError>();
        List<SheetRow> people, extras;
        try
        {
            using var book = new XLWorkbook(file);
            if (!book.TryGetWorksheet(EmployeeSheet, out _) && !book.TryGetWorksheet(ItemSheet, out _))
                throw new AppException($"The workbook needs a sheet named {EmployeeSheet} or {ItemSheet}.");
            var salaryColumns = data.Currencies.Where(c => c.IsActive).Select(c => BasicPrefix + c.Code);
            people = Sheets.Read(book, EmployeeSheet, EmployeeColumns.Concat(salaryColumns).ToList(), RequiredColumns, errors);
            extras = Sheets.Read(book, ItemSheet, ItemColumns, new[] { "EmployeeNumber", "Code", "Currency", "StartDate" }, errors);
        }
        catch (AppException) { throw; }
        catch (Exception) { throw new AppException("The file could not be read. Upload an .xlsx workbook."); }

        // numbers issued while checking are given back when nothing is imported
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var typed = people.Select(r => r.Cells.TryGetValue("EmployeeNumber", out var v) ? v.ToString().Trim() : "").Where(v => v.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var newLookups = new List<CodedItem>();
        var employees = new List<Employee>();
        var accounts = new List<EmployeeBankAccount>();
        var items = new List<RecurringItem>();
        var existingItems = new Dictionary<Guid, List<RecurringItem>>();

        void Report(SheetRow row, Exception e) =>
            errors.Add(new ImportError(row.Sheet, row.Number, e is RuleException r ? r.Field : "", e.Message));

        /* A code from the sheet. Unknown codes of the simple lists can be created on the way. */
        Guid? Lookup<T>(SheetRow row, string column, List<T> list) where T : CodedItem, new()
        {
            var code = row.Text(column)?.ToUpperInvariant();
            if (code == null) return null;
            var found = list.FirstOrDefault(x => x.Code == code);
            if (found == null)
            {
                if (!createMissingLookups) throw new RuleException(column, $"There is no {column} with the code {code}.");
                if (code.Length > 20) throw new RuleException(column, $"A new {column} code may be at most 20 characters.");
                found = new T { ClientId = data.ClientId, Code = code, Name = row.Text(column)! };
                list.Add(found);
                newLookups.Add(found);
            }
            return found.Id;
        }

        Guid Fixed(SheetRow row, string column, IEnumerable<(string Code, Guid Id)> list)
        {
            var code = row.Text(column) ?? throw new RuleException(column, $"{column} is required.");
            var found = list.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            return found.Code != null ? found.Id : throw new RuleException(column, $"There is no {column} with the code {code}. Add it under Company setup first.");
        }

        foreach (var row in people)
        {
            if (errors.Count >= MaxErrors) break;
            try
            {
                var e = new Employee { ClientId = data.ClientId };
                var hired = row.Date("HireDate") ?? throw new RuleException("HireDate", "HireDate is required.");
                var number = row.Text("EmployeeNumber")
                    ?? await EmployeeNumbers.NextAsync(_db, data.ClientId, n => data.Numbers.ContainsKey(n) || typed.Contains(n), ct);
                var request = new EmployeeData(
                    number, row.Text("Title"), row.Text("FirstName") ?? "", row.Text("MiddleName"), row.Text("Surname") ?? "",
                    row.Text("NationalId"), row.Choice("Gender", Gender.Unspecified), row.Date("DateOfBirth"), row.Choice("MaritalStatus", MaritalStatus.Unspecified),
                    row.Text("Email"), row.Text("Phone"), row.Text("Address"), row.Text("TaxNumber"), row.Text("NssaNumber"), false, false,
                    Fixed(row, "PayGroup", data.PayGroups.Select(g => (g.Code, g.Id))),
                    row.Text("Branch") == null ? null : Fixed(row, "Branch", data.Branches.Select(b => (b.Code, b.Id))),
                    Lookup(row, "Department", data.Departments), Lookup(row, "CostCentre", data.CostCentres), Lookup(row, "Grade", data.Grades),
                    Lookup(row, "JobTitle", data.JobTitles), Lookup(row, "LabourBody", data.LabourBodies),
                    row.Choice("EmploymentType", EmploymentType.Permanent), hired, row.Date("ContractEndDate"), null, null);

                // check the account and salary before accepting the employee, so a bad row adds nothing
                var rowAccounts = new List<EmployeeBankAccount>();
                if (row.Text("PaymentMethod") != null || row.Text("AccountNumber") != null || row.Text("Bank") != null)
                {
                    var method = row.Choice("PaymentMethod", PaymentMethod.Bank);
                    var account = new BankAccountDto(method, row.Text("AccountCurrency") ?? data.Currencies.First(c => c.IsBase).Code,
                        method == PaymentMethod.Bank ? Fixed(row, "Bank", data.Banks.Select(b => (b.Code, b.Id))) : null,
                        row.Text("BranchCode"), row.Text("AccountName"), row.Text("AccountNumber"), SplitType.Remainder, 0);
                    rowAccounts = EmployeeRules.Accounts(new[] { account }, e.Id, data, _protector);
                }

                var rowItems = new List<RecurringItem>();
                var basic = data.Codes.First(c => c.Code == CompanyDefaults.BasicCode);
                foreach (var column in row.Cells.Keys.Where(k => k.StartsWith(BasicPrefix, StringComparison.Ordinal)).ToList())
                {
                    var amount = row.Amount(column);
                    if (amount == null) continue;
                    var item = new RecurringItem { ClientId = data.ClientId, EmployeeId = e.Id };
                    try { EmployeeRules.Apply(item, new SaveRecurringItemRequest(basic.Id, column[BasicPrefix.Length..], amount, null, hired, null), data, rowItems); }
                    catch (RuleException ex) { throw new RuleException(column, ex.Message); }
                    rowItems.Add(item);
                }

                EmployeeRules.Apply(e, request, data, _protector);
                employees.Add(e);
                accounts.AddRange(rowAccounts);
                items.AddRange(rowItems);
                existingItems[e.Id] = rowItems.ToList();
            }
            catch (AppException ex) { Report(row, ex); }
        }

        // numbers of rows that failed above are unknown here too, so their items are reported as well
        foreach (var row in extras)
        {
            if (errors.Count >= MaxErrors) break;
            try
            {
                var number = row.Text("EmployeeNumber") ?? throw new RuleException("EmployeeNumber", "EmployeeNumber is required.");
                if (!data.Numbers.TryGetValue(number, out var employeeId)) throw new RuleException("EmployeeNumber", $"There is no employee {number}.");
                if (!existingItems.TryGetValue(employeeId, out var others))
                    existingItems[employeeId] = others = _db.RecurringItems.Where(i => i.EmployeeId == employeeId && i.ClientId == data.ClientId).ToList();
                var codeText = row.Text("Code") ?? throw new RuleException("Code", "Code is required.");
                var code = data.Codes.FirstOrDefault(c => c.Code.Equals(codeText, StringComparison.OrdinalIgnoreCase))
                    ?? throw new RuleException("Code", $"There is no transaction code {codeText}.");
                var item = new RecurringItem { ClientId = data.ClientId, EmployeeId = employeeId };
                var start = row.Date("StartDate") ?? throw new RuleException("StartDate", "StartDate is required.");
                EmployeeRules.Apply(item, new SaveRecurringItemRequest(code.Id, row.Text("Currency") ?? "", row.Amount("Amount"), row.Amount("Rate"), start, row.Date("EndDate")),
                    data, others);
                items.Add(item);
                others.Add(item);
            }
            catch (AppException ex) { Report(row, ex); }
        }

        if (errors.Count == 0 && employees.Count == 0 && items.Count == 0) errors.Add(new ImportError(EmployeeSheet, 2, "", "The file has no rows to import."));
        var today = PlanState.Today;
        await _plan.EnsureRoomForAsync(data.ClientId, employees.Count(e => e.TerminationDate == null || e.TerminationDate >= today), ct);
        var lookups = newLookups.Select(l => $"{l.GetType().Name} {l.Code}").ToList();
        if (errors.Count > 0 || checkOnly)
            return new ImportResult(false, employees.Count, items.Count, accounts.Count, lookups, errors);

        _db.AddRange(newLookups);
        _db.Employees.AddRange(employees);
        _db.EmployeeBankAccounts.AddRange(accounts);
        _db.RecurringItems.AddRange(items);
        _db.EmployeeChanges.AddRange(employees.Select(e => new EmployeeChange
        {
            ClientId = e.ClientId, EmployeeId = e.Id, Field = "Created", NewValue = "Excel import", UserName = _scope.UserName,
        }));
        var added = employees.Select(e => e.Id).ToHashSet();
        var codes = data.Codes.ToDictionary(c => c.Id, c => c.Code);
        _db.EmployeeChanges.AddRange(items.Select(i => new EmployeeChange
        {
            ClientId = i.ClientId, EmployeeId = i.EmployeeId, Field = $"{codes[i.TransactionCodeId]} {i.Currency}", IsPayData = true, UserName = _scope.UserName,
            NewValue = (added.Contains(i.EmployeeId) ? "" : "Excel import: ") + EmployeeRules.Describe(i),
        }));
        _audit.Add("employees.imported", $"{employees.Count} employees, {items.Count} recurring items, {accounts.Count} accounts", data.ClientId);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new ImportResult(true, employees.Count, items.Count, accounts.Count, lookups, errors);
    }
}
