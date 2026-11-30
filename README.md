# Payroll

Multi-company payroll and HR for Zimbabwe. C#, MySQL, Angular. See [docs/PAYROLL-PLAN.md](docs/PAYROLL-PLAN.md) for modules and roadmap.

## Layout
```
src/Payroll.Domain          entities
src/Payroll.Application     MediatR commands/queries, DTOs, permissions
src/Payroll.Infrastructure  EF Core (MySQL), sign-in, services, seeding
src/Payroll.Api             controllers, JWT, permission policies, Swagger, serves the console from wwwroot/app
web/payroll-console         Angular 21 + Tailwind 4 console
tests/Payroll.Tests         API tests over in-memory SQLite
```

## Run (development)
Needs the .NET 8 runtime, Node 24 and MySQL 8 on `127.0.0.1:3306` (the development connection string uses `root` with no password).

First time on a machine, set the secrets:
```
dotnet user-secrets set "Jwt:Key" "<32+ random characters>" -p src/Payroll.Api
dotnet user-secrets set "Seed:AdminEmail" "admin@payroll.local" -p src/Payroll.Api
dotnet user-secrets set "Seed:AdminPassword" "<temporary password>" -p src/Payroll.Api
```
The password needs 10+ characters with upper case, lower case, a digit and a symbol.

Then:
```
dotnet run --project src/Payroll.Api          # http://localhost:5230  (Swagger at /swagger)
cd web/payroll-console && npm install && npm start     # console on http://localhost:4300
```
In development the database is created and updated on start (`Database:AutoMigrate`). `npm run build` writes the console into `src/Payroll.Api/wwwroot/app`, served at `/app/`.

## Test
```
dotnet test
```

## New migration
```
dotnet ef migrations add <Name> -p src/Payroll.Infrastructure -s src/Payroll.Api -o Persistence/Migrations
```

## Production settings
`ConnectionStrings__Default`, `Jwt__Key`, `Seed__AdminEmail`, `Seed__AdminPassword`. Apply migrations with `dotnet ef database update`, or set `Database__AutoMigrate=true`.

## Access model
* The platform operator (`SuperAdmin`) creates companies, each with a first administrator, and manages roles and menus.
* Company roles: `ClientAdmin`, `PayrollOfficer`, `PayrollApprover`, `Viewer`, plus custom roles.
* Company rows are filtered by the database context, and writing another company's row is refused. Users are filtered in `UserService`.
* Permissions are read from the database on each request, so removing access takes effect at once.
* Temporary passwords must be changed at first sign-in. Five wrong passwords lock an account for 15 minutes.

## Accounts and deleting
* People sign in with their **email or username**. A username is 3 to 50 letters, digits, dots, dashes or underscores; until one is set it is the email.
* *My profile* changes name, phone, email, username and password. A new email or username needs the current password.
* Administrators can edit a user's username and email, set their password (optionally forcing a change) and delete them. A company keeps at least one active administrator.
* **Only unused records can be deleted.** Anything referenced (an employee on a payroll run, a code or list entry in use, a company with employees) is refused; make it inactive or suspend it instead.

## Payroll setup and employees
* **Order:** create a company, then under *Company setup* its pay groups (and their periods), banks and other lists, then add or import employees.
* A new company starts with USD (base) and ZWG, and the `BASIC` earning code. Check the tax flags of every code with your accountant before payroll is calculated.
* **Import:** *Import employees* gives an Excel template. A file is checked first and stored completely or not at all. It adds new employees; it does not update existing ones, apart from adding recurring items to them.
* **Platform operator:** pick the company at the top of the page (sent as the `X-Company-Id` header). Company users are always limited to their own.
* **Pay privacy:** `pay.view` and `pay.manage` cover salaries and bank accounts. Opening them is written to the audit log.

## Encryption keys
National IDs, bank account numbers and wallet numbers are encrypted with a key ring in `src/Payroll.Api/keys` (setting `DataProtection:KeysPath`). **Back it up together with the database: without it those values cannot be read.** In production put it outside the deployment folder; on Windows set `DataProtection:UseDpapi=true` (the keys then work only on that machine).

## Pay calculation (preview)
*Employees → Calculate* works out one employee's pay for a period, with the steps shown. Nothing is stored.

* **Tax rules** are dated data shared by all companies; the platform operator edits and approves them. An approved set cannot change: copy it. Until approved, every result carries a warning.
* The loaded set holds ZIMRA's 2025 USD and ZWG tables. Its *Source* text lists what is confirmed and what must be checked. **The 2027 budget changes are not loaded** (a draft at 29 November 2026); add them as a new set once enacted. The draft Finance Bill appears to tax ZWG pay on the USD table, which `singleTableCurrency` supports.
* The engine is `Payroll.Application/Engine`; its tests include the worked examples printed on ZIMRA's tables.

Assumptions to confirm with a payroll accountant:
| Topic | What the engine does |
|---|---|
| Rounding | Each line to cents, halves away from zero |
| Part periods | Prorated codes by calendar days |
| Mixed currency | Taxed on the base-currency table, then apportioned by taxable income |
| NSSA | On codes marked "Counts for NSSA", capped, ceiling scaled for weekly and fortnightly pay; deducted from taxable income |
| Accident insurance | Company rate on NSSA insurable earnings |
| ZIMDEF, standards levy | On earnings marked "Counts for levies" |
| Credits | One twelfth (or period share) of the yearly amount; blind and disability credits are not combined |
| Exchange rate | The company's latest rate on or before the pay date |

## Payroll runs
*Payroll → Payroll runs*: **Draft → Submitted → Approved → Closed**.

1. The preparer creates a run for an open period, enters units for pay priced per unit, calculates and submits. Payslips with errors block submission.
2. A **different person** approves. Approval also needs approved tax rules, and earlier periods of the pay group approved first.
3. After approval: payslip PDFs, bank, mobile wallet and cash files (CSV), and a CSV of every line. Payment details are those at the time of calculation.
4. An approved run can be reopened until it is closed. A closed period never changes.

| Role | Prepare | Approve and close | Payment files |
|---|---|---|---|
| ClientAdmin | yes | yes | yes |
| PayrollOfficer | yes | no | no |
| PayrollApprover | no | yes | yes |

So a company needs at least two users to run payroll. Yearly bonus and pension limits are counted from approved runs; amounts paid before moving to this system are not yet loadable.

**Payslip PDFs use QuestPDF's Community licence**, free for businesses under US$1 million yearly revenue; check its terms before selling the product.

## General settings
Name, colours and the payslip message (table `GeneralSetting`). The row without a company is the platform default; a company's row overrides it value by value.

## Returns and journals
* *Statutory returns*: PAYE, NSSA, ZIMDEF and standards levy by month, and annual figures with a PDF tax statement per employee. Only approved and closed runs count, by pay date, one currency at a time.
* **They are working schedules, not official upload files.** Use *Columns* to rename, reorder and add blank columns until the CSV matches the current template from TaRMS or NSSA.
* Runs calculated before this feature have no insurable earnings or wage bill stored: reopen and recalculate them (closed runs cannot be).
* *Ledger accounts* sets the accounts per code. A run's *Journal* tab gives a balanced journal, with expense split by cost centre, as CSV. Non-cash benefits are left out. Posting straight into the fiscal accounting system is not built (it needs a new endpoint there).

## Loans, leave and pay changes
* **Loans and advances:** deducted by instalment from the first period you choose. The balance is worked out from approved runs and recorded payments, so reopening a run restores it. No interest calculation or deemed benefit: enter the total to repay.
* **Leave:** a twelfth of the yearly days per completed month; working days are Monday to Friday less the public holidays you enter. Approval checks the balance. **Unpaid leave reduces basic pay** by working days away ÷ working days in the period.
* **One-off pay** (on a draft run) covers bonuses, backpay, notice pay and severance. Set each code's tax flags with your accountant; no special severance or retrenchment exemption is calculated.
* **Pay increases** end the old basic item, start the new one and can put backpay for approved periods into a draft run.
* **End employment** shows leave and loan balances, can pay out leave at the month's daily rate and settle loans.
* **Gross-up** (on an employee's Calculate tab) finds the basic pay for a wanted net pay.
* A run must be calculated again if an earlier one was approved, or a loan changed, after it was calculated.

## Employee self-service
* On an employee's **Self-service** tab, give them a sign-in (their email and a temporary password) and choose their line manager. An existing user with that email in the company is linked instead.
* Employees see only their own record: payslips (closed runs, and approved ones from the pay date), tax statements, leave, loans and requests.
* A line manager approves or rejects their team's leave; the payroll office can also do so.
* **Requests** (loan, overtime, personal details, payment details) change nothing until someone else approves them. Loans and payment details need the right to change pay. Overtime hours go into a draft run against a per-unit earning on the employee's pay.
* Not built: email or SMS notifications, multi-step approval chains, document upload.

## Moving from another system
* **People > Opening balances**: after the employees are in, enter or import (one workbook: `PayToDate`, `Leave`, `Loans`) pay so far this year, leave balances and loans still owed. The workbook imports completely or not at all.
* Pay brought forward uses up the yearly bonus and pension limits and appears on the annual return and tax statements, not on monthly returns. Changing it means unreleased runs must be calculated again, and a month it covers cannot be approved here.
* The workbook is this system's own template. No export from Belina or another product is read directly.

## Plans, sign-up and billing
* **Platform > Plans and billing** (operator): plans (monthly fee, fee per employee, employee limit), each company's subscription, invoices, and whether companies may sign up at `/app/signup`. Sign-up is closed until switched on. Email addresses are not verified.
* A company without a subscription is not limited. After the trial or paid period plus the grace days, new payroll runs are refused; records stay available and started runs can finish. The plan's employee limit applies to adding and importing employees.
* Companies raise and pay invoices under **Administration > Billing**. The operator can record a payment made outside the system. Invoices are raised on request; nothing is charged or emailed automatically.
* Online payment uses Paynow once these are set (user secrets or environment). It has been tested against a stand-in only, so make one small real payment before relying on it:

```
dotnet user-secrets set "Paynow:IntegrationId" "<id>" -p src/Payroll.Api
dotnet user-secrets set "Paynow:IntegrationKey" "<key>" -p src/Payroll.Api
dotnet user-secrets set "App:PublicUrl" "https://your-address" -p src/Payroll.Api
```

## Working in several companies
The operator ticks further companies for a user (**Users > Other companies**), for a payroll bureau. The user gets the same roles in each and switches at the top. Only the operator can then change that user. The console names the chosen company in the `X-Working-Company` header; a company that is not allowed is refused.

## Time and attendance
1. **Time > Shifts and rosters**: add shifts, a weekly work pattern, and give employees the pattern (and their clocking-machine number if it differs from the employee number). The Roster tab holds one-day exceptions.
2. Make two earnings paid per unit (overtime, and rest-day or holiday work), choose them under Settings, and give each employee their hourly rate for each on the Pay tab. The rate carries the premium; the system assumes no multiplier.
3. **Time > Timesheets**: import clockings (Excel, CSV or text with a number column and date and time; slashed dates are day first), work out hours, fix missing clockings, approve, and send to a draft run.

* A clocking belongs to the working day starting four hours before the shift, so night shifts stay with the evening they began. Clockings under two minutes apart count once.
* One in and one out on a long day has the break taken off. Overtime counts from the minimum, in whole steps. All time on a rest day or public holiday counts as the second kind.
* Approved, typed and sent days are not changed by working hours out again. Sending sets the run's units to the totals, replacing units already entered for those two earnings (the preview shows how much). An employee without a rate is left out and named.
* Lateness and absence are reported only; nothing is deducted. Employees do not see timesheets in self-service. The import has not been tried against a real clocking machine's export.

## Document numbering
**Administration > Document numbering** sets the prefix, digits and next number for employees, payroll runs, payslips, loans, leave and requests; the operator, with no company chosen, sets billing invoices. Payslips are numbered when approved and keep their number. An employee number left empty is issued automatically.

## Mobile app
Flutter app for self-service and approvals: see [mobile/payroll_app/README.md](mobile/payroll_app/README.md).

## Not done yet
* Off-cycle and reversal runs, password-protected payslip email, bank-specific file layouts, official return upload formats.
* Year-to-date totals: bonus and pension limits are treated as unused. Annualised (cumulative) tax, gross-up and benefit valuation are not built.
* Employee documents, a separate contract history, recurring items for a whole pay group, and formula-based codes.
* A second person approving bank detail changes (planned with payroll approvals).
* Two-step sign-in, passkeys, API tokens and password reset by email.
* Audit entries for companies are visible to that company; platform actions only to the operator.
* A shared Data Protection key ring and distributed rate limits, needed if more than one API instance runs.
* **Upgrade to .NET 10.** .NET 8 support ended in November 2026. The project is on .NET 8 because its packages were available offline. The upgrade also needs a MySQL provider for EF Core 10 (Pomelo had no release for it when this was written).
