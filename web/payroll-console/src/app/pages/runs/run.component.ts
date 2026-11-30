import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { PayLine } from '../../core/payroll.models';
import { Journal, Payslip, PayslipSummary, Run, RunReport, statusBadge, UnitRow } from '../../core/run.models';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { PageState } from '../../shared/page';
import { OneOffsComponent } from './one-offs.component';

const STEPS = ['Draft', 'Submitted', 'Approved', 'Closed'];
import { DialogService } from '../../shared/dialog.component';

@Component({
  selector: 'app-run',
  imports: [OneOffsComponent, DecimalPipe, FormsModule, RouterLink, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <a routerLink="/runs" class="mb-2 inline-block text-sm muted hover:underline">Back to payroll runs</a>
    @if (data(); as d) {
      <app-page-header [heading]="d.run.payGroup + ' · ' + d.run.year + ' / ' + d.run.number" [subtitle]="d.run.startDate + ' to ' + d.run.endDate + ' · pay date ' + d.run.payDate" icon="money">
        <span class="badge self-center" [class]="badge(d.run.status)">{{ d.run.status }}</span>
        @if (d.run.status === 'Draft' && auth.can('payroll.run')) {
          <button type="button" class="btn-light" [disabled]="state.busy()" (click)="remove()">Delete</button>
          <button type="button" class="btn" [disabled]="state.busy()" (click)="act('calculate', 'Calculated.')">{{ d.payslips.length ? 'Recalculate' : 'Calculate' }}</button>
          @if (d.payslips.length) { <button type="button" class="btn" [disabled]="state.busy() || d.run.errors > 0" (click)="act('submit', 'Submitted for approval.')">Submit</button> }
        }
        @if (d.run.status === 'Submitted' && auth.can('payroll.approve')) {
          <button type="button" class="btn-light" [disabled]="state.busy()" (click)="act('return', 'Returned to draft.')">Return</button>
          <button type="button" class="btn" [disabled]="state.busy() || !d.canApproveSelf || !d.rulesApproved" (click)="act('approve', 'Approved.', 'Approve this payroll?')"><app-icon name="check" [size]="16" />Approve</button>
        }
        @if (d.run.status === 'Approved' && auth.can('payroll.approve')) {
          <button type="button" class="btn-light" [disabled]="state.busy()" (click)="act('reopen', 'Reopened.', 'Reopen this run? It goes back to draft.')">Reopen</button>
          <button type="button" class="btn" [disabled]="state.busy()" (click)="act('close', 'Period closed.', 'Close this period? A closed period can never be changed.')">Close period</button>
        }
      </app-page-header>
      <app-messages [state]="state" />

      <ol class="card mb-5 flex flex-wrap gap-x-8 gap-y-2 !py-3 text-sm">
        @for (step of steps; track step; let i = $index) {
          <li class="flex items-center gap-2" [class.muted]="i > stage()">
            <span class="flex h-6 w-6 items-center justify-center rounded-full text-xs font-semibold" [class.bg-brand-700]="i <= stage()" [class.text-white]="i <= stage()" [class.panel]="i > stage()">{{ i + 1 }}</span>
            <span class="font-medium">{{ step }}</span>
            @if (step === 'Draft' && d.calculatedBy) { <span class="text-xs muted">calculated by {{ d.calculatedBy }}</span> }
            @if (step === 'Submitted' && d.submittedBy) { <span class="text-xs muted">by {{ d.submittedBy }}</span> }
            @if (step === 'Approved' && d.approvedBy) { <span class="text-xs muted">by {{ d.approvedBy }}</span> }
          </li>
        }
      </ol>

      @if (d.payslips.length && !d.rulesApproved) { <p class="warn mb-4">Calculated with tax rules that are not approved, so this run cannot be approved. Approve the rules under Tax rules, then calculate again.</p> }
      @if (d.run.status === 'Submitted' && !d.canApproveSelf && auth.can('payroll.approve')) { <p class="warn mb-4">You calculated or submitted this run, so someone else must approve it.</p> }

      <div class="mb-5 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <div class="card !p-4"><p class="label">Employees</p><p class="text-3xl font-semibold">{{ d.run.employees }}</p>
          <p class="text-xs" [class.muted]="!d.run.errors" [class.text-red-600]="d.run.errors">{{ d.run.errors ? d.run.errors + ' with errors' : 'No errors' }}</p></div>
        @for (t of d.run.totals; track t.currency) {
          <div class="card !p-4"><p class="label">Net pay {{ t.currency }}</p><p class="text-3xl font-semibold tabular-nums">{{ t.netPay | number: '1.2-2' }}</p>
            <p class="text-xs muted">Gross {{ t.earnings | number: '1.2-2' }} · deductions {{ t.deductions | number: '1.2-2' }} · employer {{ t.employerCost | number: '1.2-2' }}</p></div>
        }
      </div>

      @if (released()) {
        <div class="card mb-5 flex flex-wrap items-center gap-2 !py-3">
          <button type="button" class="btn" (click)="download('payslips.pdf', 'payslips-' + d.run.year + '-' + d.run.number + '.pdf')"><app-icon name="download" [size]="16" />All payslips (PDF)</button>
          @if (auth.can('payments.export')) {
            @for (t of d.run.totals; track t.currency) {
              @for (m of methods; track m.value) {
                <button type="button" class="btn-light" (click)="payments(t.currency, m.value)"><app-icon name="download" [size]="15" />{{ m.label }} {{ t.currency }}</button>
              }
            }
          }
        </div>
      }

      <div class="mb-4 flex flex-wrap gap-2">
        @for (t of tabs(); track t) { <button type="button" [class.btn]="tab() === t" [class.btn-light]="tab() !== t" (click)="open(t)">{{ t }}</button> }
      </div>

      @if (tab() === 'Payslips') {
        <div class="card overflow-x-auto !p-0">
          <div class="flex flex-wrap items-center gap-3 border-b border-slate-200 p-3 dark:border-slate-800">
            <input class="input max-w-xs" name="search" placeholder="Search employee" aria-label="Search employee" [ngModel]="search()" (ngModelChange)="search.set($event)">
            <span class="text-sm muted">{{ shown().length }} payslips</span>
          </div>
          <table class="table">
            <thead><tr><th>Employee</th><th>Department</th><th class="num">Gross</th><th class="num">Deductions</th><th class="num">Net pay</th><th class="num">Change</th><th></th></tr></thead>
            <tbody>
              @for (s of shown(); track s.id) {
                <tr>
                  <td><button type="button" class="link cursor-pointer text-left font-medium hover:underline" (click)="view(s)">{{ s.employeeName }}</button><span class="block text-xs muted">{{ s.employeeNumber }}</span></td>
                  <td>{{ s.department }}</td>
                  <td class="num">@for (t of s.totals; track t.currency) { <span class="block">{{ t.currency }} {{ t.earnings | number: '1.2-2' }}</span> }</td>
                  <td class="num">@for (t of s.totals; track t.currency) { <span class="block">{{ t.deductions | number: '1.2-2' }}</span> }</td>
                  <td class="num font-semibold">@for (t of s.totals; track t.currency) { <span class="block">{{ t.netPay | number: '1.2-2' }}</span> }</td>
                  <td class="num">@for (t of s.totals; track t.currency) { <span class="block muted">{{ s.netChange[t.currency] === null || s.netChange[t.currency] === undefined ? 'new' : (s.netChange[t.currency]! | number: '1.2-2') }}</span> }</td>
                  <td>@if (s.error) { <span class="badge badge-bad" [title]="s.error">{{ s.error }}</span> } @else if (s.warnings) { <span class="badge badge-warn">{{ s.warnings }} notes</span> }</td>
                </tr>
              } @empty { <tr><td colspan="7" class="!py-10 text-center muted">{{ d.payslips.length ? 'Nothing matches.' : 'Not calculated yet.' }}</td></tr> }
            </tbody>
          </table>
        </div>
      }

      @if (tab() === 'One-off pay') { <app-one-offs [runId]="id()" (changed)="refresh()" /> }

      @if (tab() === 'Units') {
        <form class="card overflow-x-auto !p-0" (ngSubmit)="saveUnits()">
          <table class="table">
            <thead><tr><th>Employee</th><th>Code</th><th>Currency</th><th class="num">Rate</th><th>Units</th></tr></thead>
            <tbody>
              @for (u of units(); track u.recurringItemId) {
                <tr><td>{{ u.employeeName }}<span class="block text-xs muted">{{ u.employeeNumber }}</span></td><td>{{ u.code }}</td><td>{{ u.currency }}</td><td class="num">{{ u.rate }}</td>
                  <td><input class="input !w-32" type="number" step="0.01" min="0" [attr.aria-label]="'Units for ' + u.employeeName + ' ' + u.code" [name]="u.recurringItemId" [(ngModel)]="u.units"></td></tr>
              } @empty { <tr><td colspan="5" class="!py-10 text-center muted">Nobody in this run has pay priced per unit.</td></tr> }
            </tbody>
          </table>
          @if (units().length) { <div class="flex justify-end p-3"><button class="btn" [disabled]="state.busy()">Save units</button></div> }
        </form>
      }

      @if (tab() === 'Reports' && report(); as r) {
        <div class="mb-3 flex justify-end"><button type="button" class="btn-light" (click)="download('summary.csv', 'payroll-' + d.run.year + '-' + d.run.number + '.csv')"><app-icon name="download" [size]="15" />Every line (CSV)</button></div>
        <div class="grid gap-5 xl:grid-cols-2">
          @for (table of [{ title: 'Totals by code', rows: r.byCode }, { title: 'Net pay by department', rows: r.netByDepartment }]; track table.title) {
            <div class="card overflow-x-auto !p-0">
              <h2 class="p-4 font-semibold">{{ table.title }}</h2>
              <table class="table">
                <thead><tr><th>Item</th><th>Currency</th><th class="num">Employees</th><th class="num">Amount</th></tr></thead>
                <tbody>@for (row of table.rows; track $index) { <tr><td>{{ row.group }}</td><td>{{ row.currency }}</td><td class="num">{{ row.employees }}</td><td class="num">{{ row.amount | number: '1.2-2' }}</td></tr> }</tbody>
              </table>
            </div>
          }
        </div>
      }

      @if (tab() === 'Journal') {
        @if (journal(); as j) {
          @if (j.missing.length) {
            <div class="warn mb-4">
              <p class="font-semibold">Set these ledger accounts before downloading:</p>
              <ul class="list-inside list-disc">@for (m of j.missing; track m) { <li>{{ m }}</li> }</ul>
              <a routerLink="/ledger" class="link font-medium">Open Ledger accounts</a>
            </div>
          }
          <div class="mb-3 flex justify-end"><button type="button" class="btn" [disabled]="j.missing.length > 0" (click)="journalFile(d.run.year, d.run.number)"><app-icon name="download" [size]="16" />Download journal (CSV)</button></div>
          <div class="card overflow-x-auto !p-0">
            <table class="table">
              <thead><tr><th>Account</th><th>Cost centre</th><th>Description</th><th>Currency</th><th class="num">Debit</th><th class="num">Credit</th></tr></thead>
              <tbody>
                @for (l of j.lines; track $index) {
                  <tr><td class="font-medium">{{ l.account.startsWith('?') ? 'Not set' : l.account }}</td><td>{{ l.costCentre }}</td><td>{{ l.description }}</td><td>{{ l.currency }}</td>
                    <td class="num">{{ l.debit ? (l.debit | number: '1.2-2') : '' }}</td><td class="num">{{ l.credit ? (l.credit | number: '1.2-2') : '' }}</td></tr>
                }
                @for (t of journalTotals(); track t.currency) {
                  <tr class="font-semibold"><td colspan="3">Total</td><td>{{ t.currency }}</td><td class="num">{{ t.debit | number: '1.2-2' }}</td><td class="num">{{ t.credit | number: '1.2-2' }}</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
      }

      @if (slip(); as s) {
        <div class="fixed inset-0 z-50 flex justify-end bg-black/50" (click)="slip.set(null)">
          <aside class="h-full w-full max-w-lg overflow-y-auto bg-white p-5 shadow-xl dark:bg-slate-900" role="dialog" aria-label="Payslip" (click)="$event.stopPropagation()">
            <div class="mb-4 flex items-start justify-between gap-3">
              <div><h2 class="text-lg font-semibold">{{ s.employeeName }}</h2><p class="text-sm muted">{{ s.employeeNumber }} {{ s.jobTitle }}{{ s.number ? ' · ' + s.number : '' }}</p></div>
              <button type="button" class="icon-btn" aria-label="Close" (click)="slip.set(null)"><app-icon name="close" /></button>
            </div>
            @if (s.error) { <p class="error mb-3">{{ s.error }}</p> }
            @if (s.warnings.length) { <ul class="warn mb-3 list-inside list-disc">@for (w of s.warnings; track $index) { <li>{{ w }}</li> }</ul> }
            @for (t of s.totals; track t.currency) {
              <table class="table mb-4">
                <tbody>
                  <tr><th colspan="2">{{ t.currency }}</th></tr>
                  @for (l of linesOf(s, t.currency); track $index) {
                    <tr><td>{{ l.name }}@if (l.type === 'EmployerContribution') { <span class="ml-1 text-xs muted">(employer)</span> }</td><td class="num">{{ l.type === 'Deduction' ? '−' : '' }}{{ l.amount | number: '1.2-2' }}</td></tr>
                  }
                  <tr><td class="font-semibold">Net pay</td><td class="num text-lg font-semibold">{{ t.netPay | number: '1.2-2' }}</td></tr>
                </tbody>
              </table>
            }
            <details class="mb-4 text-sm"><summary class="cursor-pointer font-semibold">How this was worked out</summary>
              <ol class="mt-2 list-inside list-decimal space-y-1">@for (step of s.trace; track $index) { <li>{{ step }}</li> }</ol></details>
            @if (released()) { <button type="button" class="btn" (click)="download('payslips/' + s.id + '/pdf', 'payslip-' + s.employeeNumber + '.pdf')"><app-icon name="download" [size]="16" />Download PDF</button> }
          </aside>
        </div>
      }
    } @else { <app-messages [state]="state" /> }
  `,
})
export class RunComponent implements OnInit {
  private dialog = inject(DialogService);
  private api = inject(Api);
  private router = inject(Router);
  readonly auth = inject(AuthService);
  readonly id = input.required<string>();
  readonly state = new PageState();
  readonly data = signal<Run | null>(null);
  readonly tab = signal('Payslips');
  readonly search = signal('');
  readonly units = signal<UnitRow[]>([]);
  readonly report = signal<RunReport | null>(null);
  readonly journal = signal<Journal | null>(null);
  readonly journalTotals = computed(() => {
    const totals = new Map<string, { currency: string; debit: number; credit: number }>();
    for (const l of this.journal()?.lines ?? []) {
      const t = totals.get(l.currency) ?? { currency: l.currency, debit: 0, credit: 0 };
      totals.set(l.currency, { currency: l.currency, debit: t.debit + l.debit, credit: t.credit + l.credit });
    }
    return [...totals.values()];
  });
  readonly slip = signal<Payslip | null>(null);
  readonly steps = STEPS;
  readonly badge = statusBadge;
  readonly methods = [{ value: 'Bank', label: 'Bank file' }, { value: 'MobileWallet', label: 'Mobile wallet' }, { value: 'Cash', label: 'Cash list' }];
  readonly stage = computed(() => STEPS.indexOf(this.data()?.run.status ?? 'Draft'));
  readonly released = computed(() => this.stage() >= 2);
  readonly tabs = computed(() => ['Payslips', ...(this.data()?.run.status === 'Draft' && this.auth.can('payroll.run') ? ['One-off pay', 'Units'] : []), 'Reports', ...(this.released() && this.auth.can('ledger.view') ? ['Journal'] : [])]);
  readonly shown = computed(() => {
    const q = this.search().trim().toLowerCase();
    return (this.data()?.payslips ?? []).filter(s => !q || `${s.employeeName} ${s.employeeNumber} ${s.department ?? ''}`.toLowerCase().includes(q));
  });

  ngOnInit(): void { void this.state.run(async () => this.data.set(await this.api.get<Run>(this.url()))); }

  linesOf(s: Payslip, currency: string): PayLine[] { return s.lines.filter(l => l.currency === currency); }

  async act(action: string, done: string, question?: string): Promise<void> {
    if (question && !await this.dialog.confirm(question)) return;
    const ok = await this.state.run(async () => this.data.set(await this.api.post<Run>(`${this.url()}/${action}`, {})), done);
    if (!ok) return;
    this.report.set(null);
    this.tab.set('Payslips');
  }

  async open(tab: string): Promise<void> {
    this.tab.set(tab);
    if (tab === 'Units') await this.state.run(async () => this.units.set(await this.api.get<UnitRow[]>(`${this.url()}/units`)));
    if (tab === 'Journal') await this.state.run(async () => this.journal.set(await this.api.get<Journal>(`ledger/runs/${this.id()}`)));
    if (tab === 'Reports') await this.state.run(async () => this.report.set(await this.api.get<RunReport>(`${this.url()}/report`)));
  }

  async journalFile(year: number, number: number): Promise<void> {
    await this.state.run(() => this.api.download(`ledger/runs/${this.id()}/csv`, `journal-${year}-${number}.csv`));
  }

  async refresh(): Promise<void> {
    await this.state.run(async () => this.data.set(await this.api.get<Run>(this.url())));
  }

  async saveUnits(): Promise<void> {
    const body = this.units().filter(u => u.units !== null && u.units !== undefined).map(u => ({ recurringItemId: u.recurringItemId, units: u.units }));
    await this.state.run(async () => {
      this.units.set(await this.api.put<UnitRow[]>(`${this.url()}/units`, body));
      this.data.set(await this.api.get<Run>(this.url()));
    }, 'Units saved. Calculate again to apply them.');
  }

  async view(s: PayslipSummary): Promise<void> { await this.state.run(async () => this.slip.set(await this.api.get<Payslip>(`${this.url()}/payslips/${s.id}`))); }

  async download(path: string, name: string): Promise<void> { await this.state.run(() => this.api.download(`${this.url()}/${path}`, name)); }

  async payments(currency: string, method: string): Promise<void> {
    await this.state.run(async () => {
      try { await this.api.download(`${this.url()}/payments?currency=${currency}&method=${method}`, `${method.toLowerCase()}-${currency}.csv`); }
      catch { throw new Error(`no ${method} payments`); }
    });
    if (this.state.error()) this.state.error.set(`There are no ${method === 'MobileWallet' ? 'mobile wallet' : method.toLowerCase()} payments in ${currency}, or the file could not be made.`);
  }

  async remove(): Promise<void> {
    if (!await this.dialog.confirm('Delete this draft run?')) return;
    if (await this.state.run(() => this.api.delete(this.url()))) await this.router.navigateByUrl('/runs');
  }

  private url(): string { return `payroll-runs/${this.id()}`; }
}
