# Payroll System: Modules and Roadmap

A multi-company, multi-currency payroll and HR system for Zimbabwe, comparable in scope to Belina PayrollHR, built with C#, MySQL and Angular in the same architecture as the `fiscal` project.

Status: draft for review, 29 November 2026. Code names use `Payroll.*` until a product name is chosen.

---

## 1. Architecture

### 1.1 Stack

| Layer | Choice | Compared with `fiscal` |
|---|---|---|
| Backend | **.NET 8** for now, **.NET 10 LTS** as the target, Clean Architecture, MediatR 12.4.1 | Same as `fiscal`. .NET 8 support ended in November 2026, so upgrade before go-live |
| Data | EF Core 8 + Pomelo + MySQL 8 | Same. Pomelo had no EF Core 10 release; the upgrade needs one or `MySql.EntityFrameworkCore` |
| Frontend | Angular 21 + Tailwind 4 | Same; builds into `Payroll.Api/wwwroot/app` |
| Auth | Identity, JWT + refresh token, MFA, passkeys, API tokens | Reuse |
| PDF / Excel / mail | QuestPDF, ClosedXML, MailKit | Same (check the QuestPDF licence terms for your revenue) |
| Jobs | Hosted background services | Same pattern |
| Mobile (later) | Flutter | Same pattern as `fdms_mobile` |

### 1.2 Solution layout

```
accounting/
  Payroll.slnx
  src/
    Payroll.Domain          entities, enums
    Payroll.Application     MediatR commands/queries, DTOs, Abstractions, Security (Perm),
                            Engine (pure calculation: no database, no clock)
    Payroll.Infrastructure  PayrollDbContext + migrations, services, PDF/Excel, bank files, email, jobs
    Payroll.Api             controllers, auth, middleware, Swagger, serves the console
  web/payroll-console       Angular: core/ layout/ pages/ shared/
  tests/Payroll.Tests       engine tests + end-to-end API tests
  docs/                     this plan, guides, integration spec
  deploy/                   SQL update scripts
```

### 1.3 Reused from `fiscal`

- **Tenancy:** `Client` is the employer. Every payroll table carries `ClientId` with a query filter.
- **Access:** `SectionModule -> SystemModule -> Submodule`, `Role`, `Permission`, `RolePermission`, `RoleMenu`, and `[HasPermission("x.y")]`.
- **Platform:** branches, audit log, activity log, system logs, notifications, email outbox, approvals, backups, plans and billing.
- **Request handling:** one thin handler per use case, delegating to the service that owns the rules.

Copy these in and strip everything fiscal-specific. Extracting a shared library is worth doing only once both products are stable.

### 1.4 Design rules for the payroll engine

1. **Rates are data.** Tax bands, levies, ceilings, credits and exemptions are stored per currency with an effective-from date. A budget change means new rows, not a new release.
2. **Transaction codes drive everything.** Each earning, deduction, benefit and employer contribution has flags (taxable, pensionable, NSSA, levy base, prorated, recurring), a calculation method and a ledger account.
3. **Calculation is pure.** Inputs go in, payslip lines come out. The same inputs always give the same result, which makes it testable.
4. **Closed periods never change.** Each payslip stores the rates and employee details used. Corrections go into a later period or a reversal run.
5. **Money is `decimal`**, with one documented rounding rule per statutory item.
6. **Every result is explainable.** The system keeps a step-by-step trace ("how was this PAYE worked out?").

---

## 2. Modules

### Core payroll

| # | Module | Contents |
|---|---|---|
| M1 | Platform and security | Companies, users, roles, menus, branches, audit, settings, notifications |
| M2 | Company payroll setup | Statutory numbers, pay groups (monthly, fortnightly, weekly, daily), periods and calendar, currencies and exchange rates, banks, departments, cost centres, grades, job titles, NEC and unions |
| M3 | Employees | Personal and contract details, pay by currency, split bank accounts and mobile wallets, dependants, documents, history of changes, Excel import |
| M4 | Transaction codes | Earnings, deductions, benefits in kind, employer contributions, formulas, recurring items per employee or group |
| M5 | Statutory engine | PAYE per currency, AIDS levy, tax credits, exemptions (bonus, pension and others), deemed benefits, NSSA pension and accident insurance, ZIMDEF, Standards Development Levy, NEC, medical aid, tax method (period or annualised/cumulative) |
| M6 | Payroll processing | Variable inputs (manual and Excel), run, recalculate, exceptions, compare with last period, approve, close, reopen with permission, off-cycle runs |
| M7 | Advanced pay | Gross-up from net, proration, backpay, pay increases, bonus runs, terminations and final pay, retrenchment |
| M8 | Loans and advances | Loan types, schedules, interest, deemed benefit, suspensions, settlement |
| M9 | Leave | Leave types, accrual, balances, applications, public holidays, encashment, leave provision |
| M10 | Payslips and payments | PDF payslips, password-protected email, WhatsApp, bank files per bank, EcoCash/mobile files, cash analysis |
| M11 | Reports and returns | Payroll summary, variance, cost centre, deduction schedules, ZIMRA monthly PAYE return and annual employee returns, tax certificates, NSSA and ZIMDEF schedules, report builder |
| M12 | General ledger | Journal mapping by code and cost centre; export to CSV/Excel; post to `fiscal` accounting |

### HR and extensions

| # | Module | Contents |
|---|---|---|
| M13 | Employee self-service | Payslips, tax certificates, leave, loan and overtime requests, profile changes, multi-level approvals |
| M14 | Time and attendance | Shifts, rosters, biometric import, overtime rules, timesheets feeding payroll |
| M15 | HR management | Recruitment, onboarding, contracts, appraisals, training, discipline, asset and clothing issue, organisation chart |
| M16 | Migration | Import employees, opening balances and year-to-date figures from Belina or other systems |
| M17 | SaaS and billing | Per-employee plans, Paynow, payroll bureau mode (one accountant, many companies) |
| M18 | Mobile app | Flutter self-service and approvals |

---

## 3. Core data model

| Area | Tables |
|---|---|
| Setup | `PayGroup`, `PayPeriod`, `Currency`, `ExchangeRate`, `Department`, `CostCentre`, `Grade`, `JobTitle` |
| Employee | `Employee`, `EmploymentContract`, `EmployeeBankAccount`, `Dependant`, `EmployeeDocument`, `EmployeeChange` |
| Rules | `TransactionCode`, `Formula`, `EmployeeRecurringItem`, `TaxTable`, `TaxBand`, `StatutoryRate`, `TaxCredit`, `Exemption` |
| Processing | `PayrollRun`, `PayrollInput`, `Payslip`, `PayslipLine`, `CalculationTrace`, `YearToDate` |
| Loans, leave | `Loan`, `LoanSchedule`, `LeaveType`, `LeaveBalance`, `LeaveTransaction`, `LeaveApplication` |
| Output | `PaymentBatch`, `BankFileFormat`, `GlMapping`, `PayrollJournal`, `StatutoryReturn` |

---

## 4. Roadmap

Estimates assume one full-time developer with AI assistance. They are planning figures, not commitments.

| Phase | Weeks | Delivers | Done when |
|---|---|---|---|
| **0. Foundation** | 1–2 | Solution, database, login, roles, menus, tenancy, Angular shell, tests | A company admin signs in and sees only their company |
| **1. Setup and employees** | 3–5 | M2, M3, M4, Excel import | 200 employees imported with their recurring items |
| **2. Calculation engine** | 6–9 | M5, M6 calculation, trace | Verified test cases match to the cent in USD, ZiG and mixed pay |
| **3. Run, payslips, payments** | 10–12 | Approvals, period close, payslips, bank files, basic reports | A full month runs from input to bank file |
| **4. Statutory and ledger** | 13–15 | M11 returns, M12 journals | Returns accepted by an accountant; journal balances |
| **MVP pilot** | 16–17 | Parallel run with one or two real companies | Two months reconciled against their current payroll |
| **5. Loans, leave, advanced pay** | 18–22 | M7, M8, M9 | Termination, backpay and bonus cases pass |
| **6. Self-service** | 23–26 | M13 | Staff apply for leave and download payslips |
| **7. Migration and SaaS** | 27–29 | M16, M17 | A new customer onboards without developer help |
| **8. Time and attendance** | 30–33 | M14 | Clock data becomes overtime on the payslip |
| **9. HR and mobile** | 34–42 | M15, M18 | Released module by module |

The sellable first version is the end of Phase 4 plus a successful pilot, about four months in. Loans and basic leave are likely to be requested by pilot companies; if so, move them before the pilot and allow two to three extra weeks.

---

## 5. Zimbabwe statutory items to confirm

These values must be verified against ZIMRA, NSSA, ZIMDEF and the relevant NEC before they are loaded. They are starting points only.

| Item | Starting point | Confidence |
|---|---|---|
| PAYE tax-free threshold | US$100 a month, rising to **US$150 from 1 January 2027** with adjusted bands; top rate 40% above US$3,000 | Reported from the 19 November 2026 budget; check the Finance Bill |
| AIDS levy | 3% of the tax payable, not of gross pay | Verify |
| NSSA pension | 4.5% employee + 4.5% employer, ceiling US$700 | Online sources conflict; confirm with NSSA |
| NSSA accident insurance | Employer only, rate depends on industry risk class | Confirm per company |
| ZIMDEF | 1% of the wage bill, employer | Verify |
| Standards Development Levy, NEC dues | Vary | Verify per company and industry |
| ZiG bands, bonus exemption, credits, deemed benefits | Not yet researched | Obtain from ZIMRA |
| Return formats (TaRMS) | Not yet researched | Obtain current templates |

Sources: [2027 budget coverage](https://thezimbabwemail.com/business/zimbabwe-2027-budget-paye-tax-free-threshold/), [2027 budget documents](https://www.techzim.co.zw/2027-national-budget-pdf/), [statutory deductions 2026](https://mjconsultants.co.zw/insights/every-statutory-deduction-a-zimbabwean-employer-must-make-in-2026-nssa-zimdef-standards-levy-and-apwcs/).

---

## 6. Quality, security and risk

**Testing**
- Test cases signed off by a payroll accountant, covering every band edge, ceiling, credit and mixed-currency case.
- A tax table change is released only after the same cases pass for the new effective date.
- Parallel runs against the customer's existing payroll before go-live.

**Security**
- Separate permissions for seeing salaries, entering inputs, approving and releasing payments. The person who prepares a run cannot approve it.
- Encrypt national ID and bank account numbers; log every view and export of pay data.
- Bank detail changes need a second approval.
- Daily backups with tested restores; handle personal data under the Cyber and Data Protection Act.

**Main risks**

| Risk | Response |
|---|---|
| Wrong tax results | Rates as data, traces, accountant sign-off, parallel runs |
| Mid-year rule or currency changes | Effective dating, currency never hard-coded |
| Scope too large | Hold HR, time and mobile until payroll is live with customers |
| Bank file formats differ | Configurable layouts; collect samples during Phase 1 |

**Integration with `fiscal`:** its API tokens are tied to a device and to receipt, day, offline and stock scopes. Posting payroll journals into it will need a new endpoint or token type there. Until then, export the journal as a file.

---

## 7. Needed before and during Phase 0

1. A product name.
2. Standalone product (assumed here) or a module inside `fiscal`.
3. A payroll accountant to sign off calculations.
4. A pilot company, with anonymised past payslips and its bank file samples.
