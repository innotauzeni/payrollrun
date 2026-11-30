using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Payroll.Infrastructure.Services;

namespace Payroll.Tests;

public class SaasTests
{
    private static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task Is(HttpStatusCode expected, Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(expected == response.StatusCode, $"expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static Guid Id(JsonElement e) => e.GetProperty("id").GetGuid();
    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;
    private static decimal Number(JsonElement e, string name) => e.GetProperty(name).GetDecimal();

    // ---- figures brought forward ---------------------------------------------------------------------------------
    private static object Opening(Guid employee, int through, string currency = "USD", decimal bonus = 0, decimal gross = 1300) => new
    {
        employeeId = employee, year = 2026, throughMonth = through, currency, gross, benefits = 0, taxable = 1000, nssaEmployee = 31.5, paye = 150,
        aidsLevy = 4.5, bonusExempt = bonus, pensionDeducted = 0,
    };

    private static async Task<decimal> TaxAsync(HttpClient c, Guid run) =>
        (await Ok(c.GetAsync($"/api/v1/payroll-runs/{run}/payslips/{Id((await Ok(c.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null))).GetProperty("payslips")[0])}")))
        .GetProperty("lines").EnumerateArray().Where(l => Text(l, "code") == "PAYE").Sum(l => Number(l, "amount"));

    [Fact]
    public async Task Pay_brought_forward_uses_up_yearly_limits_and_appears_on_annual_figures()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[1])))).GetProperty("run"));
        var before = await TaxAsync(w.Officer, run);

        var figure = await Ok(w.Officer.PostAsJsonAsync("/api/v1/opening", Opening(w.Employee, 1, bonus: 300)));
        // the run was calculated without it, so it cannot be submitted as it is
        await Is(HttpStatusCode.BadRequest, w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/submit", null));
        // only 100 of the 400 exemption is left for February's bonus of 300
        Assert.True(await TaxAsync(w.Officer, run) > before);
        await Is(HttpStatusCode.BadRequest, w.Officer.PostAsJsonAsync("/api/v1/opening", Opening(w.Employee, 1)));   // one row per currency
        await Is(HttpStatusCode.BadRequest, w.Officer.PostAsJsonAsync("/api/v1/opening", Opening(w.Employee, 1, "ZWG", bonus: 5)));
        await Is(HttpStatusCode.BadRequest, w.Officer.PostAsJsonAsync("/api/v1/opening", Opening(w.Employee, 13, "ZWG")));

        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/submit", null));
        await Ok(w.Approver.PostAsync($"/api/v1/payroll-runs/{run}/approve", null));
        // February is now paid here, so figures cannot claim to cover it
        await Is(HttpStatusCode.BadRequest, w.Officer.PutAsJsonAsync($"/api/v1/opening/{Id(figure)}", Opening(w.Employee, 2)));

        var annual = await Ok(w.Officer.GetAsync("/api/v1/returns/Annual?year=2026"));
        var columns = annual.GetProperty("columns").EnumerateArray().Select(c => Text(c, "field")).ToList();
        var gross = decimal.Parse(annual.GetProperty("rows")[0].GetProperty("cells")[columns.IndexOf("gross")].GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(1000m + 300m + 1300m, gross);

        await Is(HttpStatusCode.Forbidden, w.Approver.PostAsJsonAsync("/api/v1/opening", Opening(w.Employee, 1)));
    }

    [Fact]
    public async Task A_month_already_covered_by_opening_figures_cannot_be_approved()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/opening", Opening(w.Employee, 3)));
        var run = Id((await Ok(w.Officer.PostAsJsonAsync("/api/v1/payroll-runs", Id(w.Periods[2])))).GetProperty("run"));
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/calculate", null));
        await Ok(w.Officer.PostAsync($"/api/v1/payroll-runs/{run}/submit", null));
        await Is(HttpStatusCode.Conflict, w.Approver.PostAsync($"/api/v1/payroll-runs/{run}/approve", null));
    }

    private static MultipartFormDataContent Workbook(Dictionary<string, string[][]> sheets)
    {
        using var book = new XLWorkbook();
        foreach (var (name, rows) in sheets)
        {
            var sheet = book.AddWorksheet(name);
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < rows[r].Length; c++) sheet.Cell(r + 1, c + 1).SetValue(rows[r][c]);
        }
        var stream = new MemoryStream();
        book.SaveAs(stream);
        var content = new ByteArrayContent(stream.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent { { content, "file", "opening.xlsx" } };
    }

    [Fact]
    public async Task The_opening_workbook_imports_everything_or_nothing()
    {
        await using var app = new TestApp();
        var w = await PayrollRunTests.SetUpAsync(app);
        await Ok(w.Officer.PostAsJsonAsync("/api/v1/leave/types", new { code = "ANNUAL", name = "Annual", daysPerYear = 24, isPaid = true, isActive = true }));
        string[] payHead = { "EmployeeNumber", "Year", "ThroughMonth", "Currency", "Gross", "PAYE" };
        string[] leaveHead = { "EmployeeNumber", "LeaveType", "Days", "AsAtDate" };
        string[] loanHead = { "EmployeeNumber", "Name", "Currency", "Balance", "Instalment", "FirstDeduction" };
        Dictionary<string, string[][]> File(string loanEmployee) => new()
        {
            ["PayToDate"] = new[] { payHead, new[] { "E1", "2026", "2", "USD", "2600", "300" } },
            ["Leave"] = new[] { leaveHead, new[] { "E1", "ANNUAL", "11.5", "2026-03-01" } },
            ["Loans"] = new[] { loanHead, new[] { loanEmployee, "Car loan", "USD", "450", "50", "2026-03-31" } },
        };
        async Task<int> Count(string url) => (await Ok(w.Officer.GetAsync(url))).GetArrayLength();

        var bad = await Ok(w.Officer.PostAsync("/api/v1/opening/import?checkOnly=false", Workbook(File("NOBODY"))));
        Assert.False(bad.GetProperty("imported").GetBoolean());
        Assert.Equal("Loans", Text(Assert.Single(bad.GetProperty("errors").EnumerateArray()), "sheet"));
        var checkedOnly = await Ok(w.Officer.PostAsync("/api/v1/opening/import", Workbook(File("E1"))));
        Assert.False(checkedOnly.GetProperty("imported").GetBoolean());
        Assert.Empty(checkedOnly.GetProperty("errors").EnumerateArray());
        Assert.Equal(0, await Count("/api/v1/opening?year=2026"));
        Assert.Equal(0, await Count("/api/v1/loans"));

        Assert.True((await Ok(w.Officer.PostAsync("/api/v1/opening/import?checkOnly=false", Workbook(File("E1"))))).GetProperty("imported").GetBoolean());
        Assert.Equal(1, await Count("/api/v1/opening?year=2026"));
        Assert.Equal(450m, Number((await Ok(w.Officer.GetAsync("/api/v1/loans")))[0], "balance"));
        Assert.Equal(11.5m, Number((await Ok(w.Officer.GetAsync("/api/v1/leave/balances?asAt=2026-03-01")))[0], "balance"));

        // a corrected file replaces pay and leave; the same loan is not created twice
        var again = await Ok(w.Officer.PostAsync("/api/v1/opening/import?checkOnly=false", Workbook(File("E1"))));
        Assert.Single(again.GetProperty("errors").EnumerateArray());
        var corrected = File("E1");
        corrected.Remove("Loans");
        corrected["PayToDate"][1][4] = "2700";
        corrected["Leave"][1][2] = "9";
        Assert.True((await Ok(w.Officer.PostAsync("/api/v1/opening/import?checkOnly=false", Workbook(corrected)))).GetProperty("imported").GetBoolean());
        Assert.Equal(2700m, Number(Assert.Single((await Ok(w.Officer.GetAsync("/api/v1/opening?year=2026"))).EnumerateArray()), "gross"));
        Assert.Equal(9m, Number((await Ok(w.Officer.GetAsync("/api/v1/leave/balances?asAt=2026-03-01")))[0], "balance"));
        Assert.Equal(HttpStatusCode.OK, (await w.Officer.GetAsync("/api/v1/opening/template")).StatusCode);
    }

    // ---- plans, sign-up and payment ------------------------------------------------------------------------------
    private static object PlanBody(string name, decimal monthly, int? max = null) =>
        new { name, currency = "USD", monthlyFee = monthly, feePerEmployee = 1.5, maxEmployees = max, isPublic = true, isActive = true };

    private static async Task<(HttpClient Admin, Guid Company, Guid Plan)> SignUpAsync(TestApp app, HttpClient platform, int? max = 2)
    {
        var plan = Id(await Ok(platform.PostAsJsonAsync("/api/v1/plans", PlanBody("Starter", 10, max))));
        var person = new { companyName = "New Co", name = "Nia", surname = "Owner", email = "owner@newco.test", password = TestApp.NewPassword, planId = plan };
        var visitor = app.CreateClient();
        await Is(HttpStatusCode.Forbidden, visitor.PostAsJsonAsync("/api/v1/signup", person));   // closed until the operator opens it
        await Ok(platform.PutAsJsonAsync("/api/v1/plans/settings", new { signUpEnabled = true, trialDays = 30, graceDays = 7 }));
        Assert.Equal("Starter", Text((await Ok(visitor.GetAsync("/api/v1/signup"))).GetProperty("plans")[0], "name"));
        await Is(HttpStatusCode.BadRequest, visitor.PostAsJsonAsync("/api/v1/signup", person with { password = "short" }));
        await Ok(visitor.PostAsJsonAsync("/api/v1/signup", person));
        await Is(HttpStatusCode.Conflict, visitor.PostAsJsonAsync("/api/v1/signup", person));

        var auth = await TestApp.LoginAsync(visitor, person.email, TestApp.NewPassword);
        TestApp.Use(visitor, auth);
        return (visitor, auth.GetProperty("user").GetProperty("clientId").GetGuid(), plan);
    }

    private static async Task<Guid> GroupAsync(HttpClient admin) =>
        Id(await Ok(admin.PostAsJsonAsync("/api/v1/setup/pay-groups", new { code = "M", name = "Monthly", frequency = "Monthly", isActive = true })));

    private static Task<HttpResponseMessage> HireAsync(HttpClient c, Guid group, string number) =>
        c.PostAsJsonAsync("/api/v1/employees", new { employeeNumber = number, firstName = number, surname = "Staff", payGroupId = group, hireDate = "2026-01-01" });

    [Fact]
    public async Task A_new_company_signs_up_stays_within_its_plan_and_pays_to_continue()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var other = await app.CompanyAsync(platform, "Beta");
        var (admin, company, plan) = await SignUpAsync(app, platform);

        var billing = await Ok(admin.GetAsync("/api/v1/billing"));
        Assert.Equal("Trial", Text(billing.GetProperty("subscription"), "state"));
        var group = await GroupAsync(admin);
        var periods = await Ok(admin.PostAsync($"/api/v1/setup/pay-groups/{group}/periods/2026", null));
        await Ok(HireAsync(admin, group, "A1"));
        await Ok(HireAsync(admin, group, "A2"));
        await Is((HttpStatusCode)402, HireAsync(admin, group, "A3"));

        // trial and grace are over: no new payroll until paid
        await Ok(platform.PutAsJsonAsync($"/api/v1/plans/subscriptions/{company}", new { planId = plan, trialEndsOn = "2020-01-01" }));
        await Is((HttpStatusCode)402, admin.PostAsJsonAsync("/api/v1/payroll-runs", Id(periods[0])));
        var invoice = await Ok(admin.PostAsync("/api/v1/billing/invoices", null));
        Assert.Equal(13m, Number(invoice, "amount"));
        Assert.Equal(Id(invoice), Id(await Ok(admin.PostAsync("/api/v1/billing/invoices", null))));   // one open invoice at a time

        await Is(HttpStatusCode.Forbidden, admin.PostAsJsonAsync($"/api/v1/plans/invoices/{Id(invoice)}/paid", new { method = "Cash" }));
        await Is(HttpStatusCode.Forbidden, admin.GetAsync("/api/v1/plans"));
        await Is(HttpStatusCode.Forbidden, admin.PutAsJsonAsync($"/api/v1/plans/subscriptions/{company}", new { planId = plan, paidThrough = "2030-01-01" }));
        await Is(HttpStatusCode.NotFound, other.Admin.PostAsync($"/api/v1/billing/invoices/{Id(invoice)}/check", null));
        Assert.Empty((await Ok(other.Admin.GetAsync("/api/v1/billing"))).GetProperty("invoices").EnumerateArray());

        await Ok(platform.PostAsJsonAsync($"/api/v1/plans/invoices/{Id(invoice)}/paid", new { method = "Bank transfer", reference = "TT1" }));
        Assert.Equal("Active", Text((await Ok(admin.GetAsync("/api/v1/billing"))).GetProperty("subscription"), "state"));
        await Ok(admin.PostAsJsonAsync("/api/v1/payroll-runs", Id(periods[0])));
        await Is(HttpStatusCode.Conflict, platform.DeleteAsync($"/api/v1/plans/{plan}"));
        // a company that never had a subscription is not limited
        Assert.Equal("None", Text((await Ok(other.Admin.GetAsync("/api/v1/billing"))).GetProperty("subscription"), "state"));
    }

    /// <summary>Stands in for Paynow, signing its answers the way Paynow does.</summary>
    private sealed class FakePaynow : HttpMessageHandler
    {
        public const string Key = "test-integration-key";
        public string Reference = "";
        public string Status = "Created";
        public string Amount = "0.00";
        public int Started;

        public static string Signed(params (string, string)[] fields)
        {
            var hash = PaynowGateway.Hash(fields.Select(f => f.Item2), Key);
            return string.Join('&', fields.Append(("hash", hash)).Select(f => $"{f.Item1}={Uri.EscapeDataString(f.Item2)}"));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body;
            if (request.RequestUri!.AbsolutePath.EndsWith("initiatetransaction"))
            {
                Started++;
                var form = (await request.Content!.ReadAsStringAsync(ct)).Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                Reference = form["reference"];
                Amount = form["amount"];
                body = Signed(("status", "Ok"), ("browserurl", "https://www.paynow.co.zw/pay/1"), ("pollurl", "https://www.paynow.co.zw/poll/1"));
            }
            else body = Signed(("reference", Reference), ("paynowreference", "PN-1"), ("amount", Amount), ("status", Status));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded") };
        }
    }

    [Fact]
    public async Task An_online_payment_counts_only_when_Paynow_itself_confirms_the_full_amount()
    {
        var paynow = new FakePaynow();
        await using var app = new TestApp
        {
            Paynow = paynow,
            Settings = { ["Paynow:IntegrationId"] = "100", ["Paynow:IntegrationKey"] = FakePaynow.Key, ["App:PublicUrl"] = "https://payroll.example.test" },
        };
        var platform = await app.StartAsync();
        var (admin, company, plan) = await SignUpAsync(app, platform);
        await Ok(platform.PutAsJsonAsync($"/api/v1/plans/subscriptions/{company}", new { planId = plan, trialEndsOn = "2020-01-01" }));
        var invoice = Id(await Ok(admin.PostAsync("/api/v1/billing/invoices", null)));
        var start = await Ok(admin.PostAsync($"/api/v1/billing/invoices/{invoice}/pay", null));
        Assert.Equal("https://www.paynow.co.zw/pay/1", Text(start, "redirectUrl"));

        async Task<string> State() => Text(await Ok(admin.PostAsync($"/api/v1/billing/invoices/{invoice}/check", null)), "status");
        Assert.Equal("Open", await State());

        var outsider = app.CreateClient();
        Task Notice(string body) => Ok(outsider.PostAsync("/api/v1/billing/paynow/result", new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded")));
        // a forged notice changes nothing, and a signed one only makes us ask Paynow
        await Notice($"reference={paynow.Reference}&status=Paid&amount=999&hash=ABC");
        await Notice(FakePaynow.Signed(("reference", paynow.Reference), ("amount", paynow.Amount), ("status", "Paid")));
        Assert.Equal("Open", Text((await Ok(admin.GetAsync("/api/v1/billing"))).GetProperty("invoices")[0], "status"));

        var full = paynow.Amount;
        paynow.Status = "Paid";
        paynow.Amount = "0.01";
        Assert.Equal("Open", await State());
        paynow.Amount = full;
        await Notice(FakePaynow.Signed(("reference", paynow.Reference), ("amount", full), ("status", "Paid")));
        var after = await Ok(admin.GetAsync("/api/v1/billing"));
        Assert.Equal("Paid", Text(after.GetProperty("invoices")[0], "status"));
        Assert.Equal("PN-1", Text(after.GetProperty("invoices")[0], "paymentReference"));
        Assert.Equal("Active", Text(after.GetProperty("subscription"), "state"));
        await Is(HttpStatusCode.Conflict, admin.PostAsync($"/api/v1/billing/invoices/{invoice}/pay", null));
        Assert.Equal(1, paynow.Started);
    }

    // ---- one user, several companies -----------------------------------------------------------------------------
    [Fact]
    public async Task A_bureau_user_works_only_in_the_companies_the_operator_allows()
    {
        await using var app = new TestApp();
        var platform = await app.StartAsync();
        var a = await app.CompanyAsync(platform, "Alpha");
        var b = await app.CompanyAsync(platform, "Beta");
        var c = await app.CompanyAsync(platform, "Gamma");
        var bGroup = await GroupAsync(b.Admin);
        await Ok(HireAsync(b.Admin, bGroup, "B1"));
        var user = (await Ok(a.Admin.PostAsJsonAsync("/api/v1/users",
            new { email = "bureau@alpha.test", name = "Bee", surname = "Row", temporaryPassword = TestApp.Password, roles = new[] { "PayrollOfficer" } }))).GetProperty("id").GetString()!;
        var bureau = await app.SignInAndSetPasswordAsync("bureau@alpha.test");

        await Is(HttpStatusCode.Forbidden, a.Admin.PutAsJsonAsync($"/api/v1/users/{user}/companies", new[] { b.Id }));
        await Ok(platform.PutAsJsonAsync($"/api/v1/users/{user}/companies", new[] { b.Id }));

        async Task<HttpResponseMessage> In(Guid? company, HttpMethod method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = body == null ? null : JsonContent.Create(body) };
            if (company != null) request.Headers.Add("X-Working-Company", company.ToString());
            return await bureau.SendAsync(request);
        }
        async Task<int> Staff(Guid? company) => (await Ok(In(company, HttpMethod.Get, "/api/v1/employees"))).GetProperty("total").GetInt32();

        Assert.Equal(0, await Staff(null));
        Assert.Equal(1, await Staff(b.Id));
        await Ok(In(b.Id, HttpMethod.Post, "/api/v1/employees", new { employeeNumber = "B2", firstName = "Two", surname = "Staff", payGroupId = bGroup, hireDate = "2026-01-01" }));
        Assert.Equal(0, await Staff(a.Id));
        await Is(HttpStatusCode.Forbidden, In(c.Id, HttpMethod.Get, "/api/v1/employees"));
        var me = await Ok(In(null, HttpMethod.Get, "/api/v1/auth/me"));
        Assert.Equal(new[] { "Alpha", "Beta" }, me.GetProperty("companies").EnumerateArray().Select(x => Text(x, "name")).ToArray());

        // the home administrator could otherwise take over the password and with it company B
        await Is(HttpStatusCode.Forbidden, a.Admin.PostAsJsonAsync($"/api/v1/users/{user}/reset-password", new { temporaryPassword = TestApp.Password, mustChange = true }));
        Assert.Contains((await Ok(b.Admin.GetAsync("/api/v1/audit"))).GetProperty("items").EnumerateArray(), x => Text(x, "action") == "access.company-given");

        await Ok(platform.PutAsJsonAsync($"/api/v1/users/{user}/companies", Array.Empty<Guid>()));
        await Is(HttpStatusCode.Forbidden, In(b.Id, HttpMethod.Get, "/api/v1/employees"));   // refused, not quietly moved home
        Assert.Equal(0, await Staff(null));
    }
}
