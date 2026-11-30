import { Component, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { money, Picker, pickerOptions, today } from '../core/leave.models';
import { Currency, EmployeeOptions } from '../core/payroll.models';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

interface Loan {
  number?: string;
  id: string; employeeId: string; employeeNumber: string; employeeName: string; name: string; currency: string; principal: number; totalToRepay: number;
  instalment: number; issuedOn: string; firstDeduction: string; status: string; deductInFull: boolean; repaid: number; balance: number;
}
interface Entry { date: string; description: string; amount: number; balance: number }

const state = (l: Loan) => l.balance <= 0 ? 'Repaid' : l.status;

@Component({
  selector: 'app-loans',
  imports: [FormsModule, DrawerComponent, IconComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Loans and advances" icon="money" subtitle="Repaid through payroll; balances follow approved runs" />
    <app-resource-list [config]="config" />

    @if (statement(); as s) {
      <app-drawer heading="Loan statement" [subtitle]="s.loan.employeeName + ' · ' + s.loan.name" (closed)="statement.set(null)">
        <table class="table">
          <thead><tr><th>Date</th><th>Entry</th><th class="num">Amount</th><th class="num">Balance</th></tr></thead>
          <tbody>@for (e of s.entries; track $index) { <tr><td class="whitespace-nowrap">{{ e.date }}</td><td>{{ e.description }}</td><td class="num">{{ format(e.amount) }}</td><td class="num font-semibold">{{ format(e.balance) }}</td></tr> }</tbody>
        </table>
      </app-drawer>
    }

    @if (paying(); as loan) {
      <app-drawer heading="Payment outside payroll" [subtitle]="loan.employeeName + ' · balance ' + loan.currency + ' ' + format(loan.balance)" (closed)="paying.set(null)">
        @if (state_.error()) { <p class="error mb-4" role="alert">{{ state_.error() }}</p> }
        <form id="payment-form" class="grid gap-4 sm:grid-cols-2" (ngSubmit)="pay(loan)">
          <label><span class="label">Amount</span><input class="input" type="number" step="0.01" min="0" name="amount" [(ngModel)]="payment.amount"></label>
          <label><span class="label">Date paid</span><input class="input" type="date" name="paidOn" [(ngModel)]="payment.paidOn"></label>
          <label class="sm:col-span-2"><span class="label">Note</span><input class="input" name="note" [(ngModel)]="payment.note" maxlength="200"></label>
        </form>
        <button footer type="button" class="btn-light" (click)="paying.set(null)">Cancel</button>
        <button footer type="submit" form="payment-form" class="btn" [disabled]="state_.busy() || !payment.amount || !payment.paidOn"><app-icon name="check" [size]="16" />Record payment</button>
      </app-drawer>
    }
  `,
})
export class LoansComponent {
  private api = inject(Api);
  private manage = inject(AuthService).can('pay.manage');
  private list = viewChild.required(ResourceListComponent<Loan>);
  private employees: Picker[] = [];
  private currencies: Currency[] = [];
  readonly state_ = new PageState();
  readonly statement = signal<{ loan: Loan; entries: Entry[] } | null>(null);
  readonly paying = signal<Loan | null>(null);
  readonly format = money;
  payment = { amount: null as number | null, paidOn: today(), note: '' };

  readonly config: Resource<Loan> = {
    singular: 'Loan',
    load: async () => {
      this.employees = await this.api.get<Picker[]>('pay-changes/employees');
      this.currencies = (await this.api.get<EmployeeOptions>('employees/options')).currencies.filter(c => c.isActive);
      return this.api.get<Loan[]>('loans');
    },
    id: l => l.id,
    title: l => l.employeeName,
    subtitle: l => [l.number, l.name].filter(Boolean).join(' · '),
    tags: l => [{ text: state(l), tone: l.balance <= 0 ? 'badge-off' : l.status === 'Active' ? 'badge-on' : 'badge-warn' },
      ...(l.deductInFull && l.balance > 0 ? [{ text: 'Settle in full', tone: 'badge-info' as const }] : [])],
    columns: [
      { label: 'Total to repay', value: l => `${l.currency} ${money(l.totalToRepay)}` },
      { label: 'Instalment', value: l => money(l.instalment) },
      { label: 'Balance', value: l => money(l.balance) },
      { label: 'State', value: state },
    ],
    details: l => [['Employee', `${l.employeeName} (${l.employeeNumber})`], ['Loan', l.name], ['Amount lent', `${l.currency} ${money(l.principal)}`],
      ['Total to repay', money(l.totalToRepay)], ['Instalment each period', money(l.instalment)], ['Repaid', money(l.repaid)], ['Balance', money(l.balance)],
      ['Issued', l.issuedOn], ['Deductions from', l.firstDeduction], ['State', state(l)]],
    fields: [
      { key: 'employeeId', label: 'Employee', type: 'select', required: true, wide: true, options: () => pickerOptions(this.employees) },
      { key: 'name', label: 'What it is for', required: true, max: 100 },
      { key: 'currency', label: 'Currency', type: 'select', required: true, options: () => this.currencies.map(c => ({ value: c.code, label: c.code })) },
      { key: 'principal', label: 'Amount lent', type: 'number', required: true },
      { key: 'totalToRepay', label: 'Total to repay', type: 'number', required: true, hint: 'The amount lent plus any agreed interest.' },
      { key: 'instalment', label: 'Instalment each period', type: 'number', required: true },
      { key: 'issuedOn', label: 'Issued on', type: 'date', required: true },
      { key: 'firstDeduction', label: 'Start deducting from', type: 'date', required: true },
      { key: 'status', label: 'Deductions', type: 'select', options: () => [{ value: 'Active', label: 'Active' }, { value: 'Suspended', label: 'Suspended' }] },
    ],
    model: l => ({
      employeeId: l?.employeeId ?? '', name: l?.name ?? '', currency: l?.currency ?? this.currencies[0]?.code ?? '', principal: l?.principal ?? null,
      totalToRepay: l?.totalToRepay ?? null, instalment: l?.instalment ?? null, issuedOn: l?.issuedOn ?? today(), firstDeduction: l?.firstDeduction ?? today(), status: l?.status ?? 'Active',
    }),
    save: (m, l) => l ? this.api.put(`loans/${l.id}`, m) : this.api.post('loans', m),
    remove: l => this.api.delete(`loans/${l.id}`),
    canCreate: this.manage,
    canEdit: () => this.manage,
    canDelete: l => this.manage && l.repaid === 0,
    actions: [
      { label: 'Statement', icon: 'history', run: l => this.show(l) },
      { label: 'Record payment', icon: 'money', show: l => this.manage && l.balance > 0, run: l => this.startPayment(l) },
    ],
  };

  async show(loan: Loan): Promise<void> {
    await this.list().state.run(async () => this.statement.set({ loan, entries: await this.api.get<Entry[]>(`loans/${loan.id}/statement`) }));
  }

  startPayment(loan: Loan): void {
    this.payment = { amount: null, paidOn: today(), note: '' };
    this.state_.error.set('');
    this.paying.set(loan);
  }

  async pay(loan: Loan): Promise<void> {
    if (!this.payment.amount) return;
    if (!await this.state_.run(() => this.api.post(`loans/${loan.id}/payments`, this.payment))) return;
    this.paying.set(null);
    await this.list().reload();
    this.list().state.message.set('Payment recorded.');
  }
}
