using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payroll.Application.Abstractions;
using Payroll.Domain.Entities;
using Payroll.Infrastructure.Persistence;

namespace Payroll.Tests;

public class PayrollSetupTests
{
    private static async Task<JsonElement> Json(HttpClient client, string url) => await client.GetFromJsonAsync<JsonElement>(url);

    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static Task<JsonElement> Post(HttpClient c, string url, object body) => Ok(c.PostAsJsonAsync(url, body));

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();

    private static async Task<Guid> PayGroupAsync(HttpClient c) =>
        Id(await Post(c, "/api/v1/setup/pay-groups", new { code = "MONTH", name = "Monthly staff", frequency = "Monthly", isActive = true }));

    private static async Task<Guid> BankAsync(HttpClient c) =>
        Id(await Post(c, "/api/v1/setup/lists/Banks", new { code = "CBZ", name = "CBZ Bank", isActive = true }));

    private static object Person(Guid payGroup, string number, string? nationalId = null, Guid? department = null) => new
    {
        employeeNumber = number, firstName = "Rudo", surname = "Dube", nationalId, gender = "Female", maritalStatus = "Single",
        payGroupId = payGroup, departmentId = department, employmentType = "Permanent", hireDate = "2026-01-05",
    };

    private static async Task<Guid> BasicCodeAsync(HttpClient c) =>
        Id((await Json(c, "/api/v1/transaction-codes")).EnumerateArray().Single(x => x.GetProperty("code").GetString() == "BASIC"));

    private static object Salary(Guid code, decimal amount, string start = "2026-01-05", string? end = null, string currency = "USD") =>
        new { transactionCodeId = code, currency, amount, startDate = start, endDate = end };

    private static async Task<HttpClient> UserAsync(TestApp app, HttpClient admin, string email, string role)
    {
        await Post(admin, "/api/v1/users", new { email, name = "U", surname = role, temporaryPassword = TestApp.Password, roles = new[] { role } });
        return await app.SignInAndSetPasswordAsync(email);
    }

    // ---- setup -------------------------------------------------------------------------------------------------
    [Fact]
    public async Task A_new_company_starts_with_currencies_and_basic_pay()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");

        var currencies = (await Json(a.Admin, "/api/v1/setup/currencies")).EnumerateArray().ToList();
        Assert.Equal(new[] { "USD", "ZWG" }, currencies.Select(c => c.GetProperty("code").GetString()));
        Assert.True(currencies[0].GetProperty("isBase").GetBoolean());
        await BasicCodeAsync(a.Admin);
    }

    [Fact]
    public async Task Periods_are_generated_once_and_lock_the_calendar()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        var group = await PayGroupAsync(a.Admin);

        var periods = await Ok(a.Admin.PostAsync($"/api/v1/setup/pay-groups/{group}/periods/2027", null));
        Assert.Equal(12, periods.GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await a.Admin.PostAsync($"/api/v1/setup/pay-groups/{group}/periods/2027", null)).StatusCode);

        var change = await a.Admin.PutAsJsonAsync($"/api/v1/setup/pay-groups/{group}",
            new { code = "MONTH", name = "Monthly staff", frequency = "Weekly", anchorDate = "2027-01-04", isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
    }

    // ---- employees ---------------------------------------------------------------------------------------------
    [Fact]
    public async Task National_ids_and_account_numbers_are_encrypted_and_history_is_kept()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        var group = await PayGroupAsync(a.Admin);
        var bank = await BankAsync(a.Admin);
        var employee = Id(await Post(a.Admin, "/api/v1/employees", Person(group, "e001", "63-123456 A 42")));

        await Ok(a.Admin.PutAsJsonAsync($"/api/v1/employees/{employee}/bank-accounts", new[]
        {
            new { method = "Bank", currency = "USD", bankId = bank, accountNumber = "00123456789", splitType = "Remainder", splitValue = 0 },
        }));

        using (var scope = app.Services.CreateScope())
        {
            await using var db = new PayrollDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<PayrollDbContext>>(), new SystemCallerScope());
            var stored = await db.Employees.SingleAsync();
            Assert.Equal("E001", stored.EmployeeNumber);
            Assert.DoesNotContain("123456", stored.NationalIdProtected);
            Assert.DoesNotContain("123456", (await db.EmployeeBankAccounts.SingleAsync()).AccountNumberProtected);
            Assert.All(await db.EmployeeChanges.ToListAsync(), c => Assert.DoesNotContain("00123456789", c.NewValue ?? ""));
        }
        Assert.Equal("63-123456 A 42", (await Json(a.Admin, $"/api/v1/employees/{employee}")).GetProperty("data").GetProperty("nationalId").GetString());

        // the same id written differently is still the same person
        var duplicate = await a.Admin.PostAsJsonAsync("/api/v1/employees", Person(group, "E002", "63123456a42"));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task A_viewer_sees_staff_but_no_pay_and_a_masked_national_id()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        var employee = Id(await Post(a.Admin, "/api/v1/employees", Person(await PayGroupAsync(a.Admin), "E001", "63-123456A42")));
        await Post(a.Admin, $"/api/v1/employees/{employee}/items", Salary(await BasicCodeAsync(a.Admin), 900));
        var viewer = await UserAsync(app, a.Admin, "viewer@alpha.test", "Viewer");

        Assert.Equal("•••A42", (await Json(viewer, $"/api/v1/employees/{employee}")).GetProperty("data").GetProperty("nationalId").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/v1/employees/{employee}/items")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/v1/employees/{employee}/bank-accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/v1/employees", Person(Guid.NewGuid(), "E9"))).StatusCode);
        var history = (await Json(viewer, $"/api/v1/employees/{employee}/history")).EnumerateArray().Select(h => h.GetProperty("field").GetString()).ToList();
        Assert.Equal(new[] { "Created" }, history);
        Assert.Equal(2, (await Json(a.Admin, $"/api/v1/employees/{employee}/history")).GetArrayLength());
    }

    [Fact]
    public async Task One_company_cannot_use_or_see_anothers_records()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Bravo");
        var aGroup = await PayGroupAsync(a.Admin);
        var bGroup = await PayGroupAsync(b.Admin);
        var aDepartment = Id(await Post(a.Admin, "/api/v1/setup/lists/Departments", new { code = "FIN", name = "Finance", isActive = true }));
        var employee = Id(await Post(a.Admin, "/api/v1/employees", Person(aGroup, "E001")));
        var aCode = await BasicCodeAsync(a.Admin);

        Assert.Equal(0, (await Json(b.Admin, "/api/v1/employees")).GetProperty("total").GetInt32());
        foreach (var url in new[] { "", "/items", "/bank-accounts", "/dependants", "/history" })
            Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.GetAsync($"/api/v1/employees/{employee}{url}")).StatusCode);

        // references to another company's rows are refused
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Admin.PostAsJsonAsync("/api/v1/employees", Person(aGroup, "E001"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Admin.PostAsJsonAsync("/api/v1/employees", Person(bGroup, "E001", department: aDepartment))).StatusCode);
        var bEmployee = Id(await Post(b.Admin, "/api/v1/employees", Person(bGroup, "E001")));
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Admin.PostAsJsonAsync($"/api/v1/employees/{bEmployee}/items", Salary(aCode, 5))).StatusCode);

        // the header that lets the operator pick a company does nothing for a company user
        b.Admin.DefaultRequestHeaders.Add("X-Company-Id", a.Id.ToString());
        var seen = (await Json(b.Admin, "/api/v1/employees")).GetProperty("items").EnumerateArray().Single();
        Assert.Equal(bEmployee, Id(seen));

        // the operator must pick one, and then sees exactly that company
        Assert.Equal(HttpStatusCode.BadRequest, (await platform.GetAsync("/api/v1/employees")).StatusCode);
        platform.DefaultRequestHeaders.Add("X-Company-Id", a.Id.ToString());
        Assert.Equal(employee, Id((await Json(platform, "/api/v1/employees")).GetProperty("items").EnumerateArray().Single()));
    }

    [Fact]
    public async Task Recurring_items_may_not_overlap()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        var employee = Id(await Post(a.Admin, "/api/v1/employees", Person(await PayGroupAsync(a.Admin), "E001")));
        var basic = await BasicCodeAsync(a.Admin);
        var url = $"/api/v1/employees/{employee}/items";
        await Post(a.Admin, url, Salary(basic, 900, "2026-01-05", "2026-06-30"));

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PostAsJsonAsync(url, Salary(basic, 950, "2026-06-30"))).StatusCode);
        await Post(a.Admin, url, Salary(basic, 950, "2026-07-01"));
        await Post(a.Admin, url, Salary(basic, 4000, "2026-01-05", currency: "ZWG"));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PostAsJsonAsync(url, Salary(basic, 0, currency: "ZWG"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PostAsJsonAsync(url, Salary(basic, 1, currency: "GBP"))).StatusCode);
    }

    [Fact]
    public async Task Bank_splits_need_exactly_one_remainder_per_currency()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        var employee = Id(await Post(a.Admin, "/api/v1/employees", Person(await PayGroupAsync(a.Admin), "E001")));
        var url = $"/api/v1/employees/{employee}/bank-accounts";
        object Cash(string split, decimal value) => new { method = "Cash", currency = "USD", splitType = split, splitValue = value };

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PutAsJsonAsync(url, new[] { Cash("Percent", 50) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PutAsJsonAsync(url, new[] { Cash("Remainder", 0), Cash("Remainder", 0) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PutAsJsonAsync(url, new[] { Cash("Remainder", 0), Cash("Percent", 60), Cash("Percent", 50) })).StatusCode);
        Assert.Equal(2, (await Ok(a.Admin.PutAsJsonAsync(url, new[] { Cash("Percent", 60), Cash("Remainder", 0) }))).GetArrayLength());
    }

    [Fact]
    public async Task Every_company_table_is_filtered()
    {
        await using var app = new TestApp();
        await app.StartAsync();
        using var scope = app.Services.CreateScope();
        var model = scope.ServiceProvider.GetRequiredService<PayrollDbContext>().Model;
        var owned = model.GetEntityTypes().Where(t => typeof(ITenantOwned).IsAssignableFrom(t.ClrType)).ToList();
        Assert.True(owned.Count >= 18);
        Assert.All(owned, t => Assert.NotNull(t.GetQueryFilter()));
    }

    // ---- import ------------------------------------------------------------------------------------------------
    private static byte[] Workbook(IEnumerable<string[]> employees, IEnumerable<string[]>? items = null)
    {
        using var book = new XLWorkbook();
        void Sheet(string name, IEnumerable<string[]> rows)
        {
            var sheet = book.AddWorksheet(name);
            var r = 1;
            foreach (var row in rows)
            {
                for (var c = 0; c < row.Length; c++) sheet.Cell(r, c + 1).SetValue(row[c]);
                r++;
            }
        }
        Sheet("Employees", employees);
        if (items != null) Sheet("RecurringItems", items);
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static async Task<JsonElement> Import(HttpClient client, byte[] file, bool checkOnly, bool createLists = false)
    {
        var content = new MultipartFormDataContent();
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(part, "file", "staff.xlsx");
        return await Ok(client.PostAsync($"/api/v1/employees/import?checkOnly={checkOnly}&createMissingLookups={createLists}", content));
    }

    private static readonly string[] Headings =
        { "EmployeeNumber", "FirstName", "Surname", "HireDate", "PayGroup", "Department", "Bank", "AccountNumber", "BasicSalaryUSD", "BasicSalaryZWG" };

    [Fact]
    public async Task Two_hundred_employees_are_imported_with_their_recurring_items()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        await PayGroupAsync(a.Admin);
        await BankAsync(a.Admin);
        await Post(a.Admin, "/api/v1/transaction-codes", new
        {
            code = "TRANSPORT", name = "Transport allowance", type = "Earning", method = "FixedAmount", taxable = true, isActive = true,
        });
        var numbers = Enumerable.Range(1, 200).Select(i => $"E{i:000}").ToList();
        var file = Workbook(
            numbers.Select((n, i) => new[] { n, "First" + i, "Surname" + i, "2026-01-05", "MONTH", i % 2 == 0 ? "OPS" : "FIN", "CBZ", $"00{i:0000000}", "1,250.50", "" })
                .Prepend(Headings),
            numbers.Select(n => new[] { n, "TRANSPORT", "USD", "75", "", "2026-01-05", "" })
                .Prepend(new[] { "EmployeeNumber", "Code", "Currency", "Amount", "Rate", "StartDate", "EndDate" }));

        var check = await Import(a.Admin, file, checkOnly: true, createLists: true);
        Assert.Empty(check.GetProperty("errors").EnumerateArray());
        Assert.False(check.GetProperty("imported").GetBoolean());
        Assert.Equal(0, (await Json(a.Admin, "/api/v1/employees")).GetProperty("total").GetInt32());
        Assert.Empty((await Json(a.Admin, "/api/v1/setup/lists/Departments")).EnumerateArray());

        var result = await Import(a.Admin, file, checkOnly: false, createLists: true);
        Assert.True(result.GetProperty("imported").GetBoolean());
        Assert.Equal(200, result.GetProperty("employees").GetInt32());
        Assert.Equal(400, result.GetProperty("recurringItems").GetInt32());
        Assert.Equal(200, result.GetProperty("bankAccounts").GetInt32());
        Assert.Equal(2, (await Json(a.Admin, "/api/v1/setup/lists/Departments")).GetArrayLength());

        var first = (await Json(a.Admin, "/api/v1/employees?search=E001")).GetProperty("items").EnumerateArray().Single();
        var items = (await Json(a.Admin, $"/api/v1/employees/{Id(first)}/items")).EnumerateArray().ToList();
        Assert.Equal(1250.50m, items.Single(i => i.GetProperty("code").GetString() == "BASIC").GetProperty("amount").GetDecimal());
        var account = (await Json(a.Admin, $"/api/v1/employees/{Id(first)}/bank-accounts")).EnumerateArray().Single();
        Assert.Equal("000000000", account.GetProperty("accountNumber").GetString());

        // the same file again is refused as a whole
        var again = await Import(a.Admin, file, checkOnly: false, createLists: true);
        Assert.False(again.GetProperty("imported").GetBoolean());
        Assert.Equal(200, (await Json(a.Admin, "/api/v1/employees")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task One_bad_row_stops_the_whole_import_and_is_named()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        await PayGroupAsync(a.Admin);
        var file = Workbook(new[]
        {
            Headings,
            new[] { "E001", "Good", "Row", "2026-01-05", "MONTH", "", "", "", "500", "" },
            new[] { "E002", "Bad", "Salary", "2026-01-05", "MONTH", "", "", "", "500,75", "" },
            new[] { "E001", "Repeated", "Number", "2026-01-05", "MONTH", "", "", "", "", "" },
            new[] { "E004", "No", "Group", "2026-01-05", "WEEK", "", "", "", "", "" },
            new[] { "E005", "Unknown", "Department", "2026-01-05", "MONTH", "NOPE", "", "", "", "" },
        });

        var result = await Import(a.Admin, file, checkOnly: false);

        Assert.False(result.GetProperty("imported").GetBoolean());
        var errors = result.GetProperty("errors").EnumerateArray().Select(e => $"{e.GetProperty("row").GetInt32()} {e.GetProperty("column").GetString()}").ToList();
        Assert.Equal(new[] { "3 BasicSalaryUSD", "4 EmployeeNumber", "5 PayGroup", "6 Department" }, errors);
        Assert.Equal(0, (await Json(a.Admin, "/api/v1/employees")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task The_template_can_be_filled_in_and_a_broken_file_is_refused()
    {
        await using var app = new TestApp();
        var a = await app.CompanyAsync(await app.StartAsync(), "Alpha");
        var bytes = await a.Admin.GetByteArrayAsync("/api/v1/employees/import/template");
        using var book = new XLWorkbook(new MemoryStream(bytes));
        var headings = book.Worksheet("Employees").Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("BasicSalaryUSD", headings);
        Assert.Contains("BasicSalaryZWG", headings);

        var content = new MultipartFormDataContent { { new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "x.xlsx" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Admin.PostAsync("/api/v1/employees/import", content)).StatusCode);
    }
}
