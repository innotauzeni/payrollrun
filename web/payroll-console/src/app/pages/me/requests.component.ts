import { Component, inject, viewChild } from '@angular/core';
import { Api } from '../../core/api.service';
import { today } from '../../core/leave.models';
import { KIND_NAME, MyOptions, StaffRequest, STATUS_TONE } from '../../core/self.models';
import { DialogService } from '../../shared/dialog.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { utc } from '../../shared/page';
import { Field, Model, Resource, ResourceListComponent } from '../../shared/resource-list.component';

const only = (...kinds: string[]) => (m: Model) => kinds.includes(m['kind']);
const bank = (m: Model) => m['kind'] === 'BankAccount';

@Component({
  selector: 'app-my-requests',
  imports: [PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="My requests" icon="mail" subtitle="Loans, overtime and changes to your details. Nothing changes until it is approved." />
    <app-resource-list [config]="config" />
  `,
})
export class MyRequestsComponent {
  private api = inject(Api);
  private dialog = inject(DialogService);
  private list = viewChild.required(ResourceListComponent<StaffRequest>);
  private options: MyOptions = { leaveTypes: [], banks: [], currencies: [] };

  private fields: Field[] = [
    { key: 'kind', label: 'What do you need?', type: 'select', required: true, wide: true, options: () => Object.entries(KIND_NAME).map(([value, label]) => ({ value, label })) },
    { key: 'amount', label: 'Amount', type: 'number', required: true, show: only('Loan') },
    { key: 'months', label: 'Months to repay', type: 'number', required: true, show: only('Loan') },
    { key: 'date', label: 'Day worked', type: 'date', required: true, show: only('Overtime') },
    { key: 'hours', label: 'Hours', type: 'number', required: true, show: only('Overtime') },
    { key: 'method', label: 'Paid by', type: 'select', show: bank, options: () => [{ value: 'Bank', label: 'Bank' }, { value: 'MobileWallet', label: 'Mobile wallet' }, { value: 'Cash', label: 'Cash' }] },
    { key: 'currency', label: 'Currency', type: 'select', required: true, show: only('Loan', 'BankAccount'), options: () => this.options.currencies.map(c => ({ value: c, label: c })) },
    { key: 'bankId', label: 'Bank', type: 'select', required: true, show: m => bank(m) && m['method'] === 'Bank', options: () => this.options.banks.map(b => ({ value: b.id, label: b.name })) },
    { key: 'branchCode', label: 'Branch code', max: 20, show: m => bank(m) && m['method'] === 'Bank' },
    { key: 'accountNumber', label: 'Account or wallet number', required: true, max: 34, show: m => bank(m) && m['method'] !== 'Cash' },
    { key: 'accountName', label: 'Account name', max: 200, show: m => bank(m) && m['method'] !== 'Cash' },
    { key: 'phone', label: 'New phone', max: 50, show: only('PersonalDetails') },
    { key: 'email', label: 'New email', type: 'email', max: 200, show: only('PersonalDetails') },
    { key: 'address', label: 'New address', type: 'textarea', wide: true, max: 500, show: only('PersonalDetails'), hint: 'Fill in only what should change.' },
    { key: 'reason', label: 'Reason or work done', type: 'textarea', wide: true, required: true, max: 300, show: only('Loan', 'Overtime') },
  ];

  readonly config: Resource<StaffRequest> = {
    singular: 'Request',
    load: async () => {
      this.options = await this.api.get<MyOptions>('self/options');
      return this.api.get<StaffRequest[]>('self/requests');
    },
    id: r => r.id,
    title: r => KIND_NAME[r.kind],
    subtitle: r => [r.number, r.summary].filter(Boolean).join(' · '),
    tags: r => [{ text: r.status, tone: STATUS_TONE[r.status] }],
    columns: [{ label: 'Sent', value: r => new Date(utc(r.createdAt)).toLocaleDateString() }, { label: 'State', value: r => r.status }, { label: 'Reply', value: r => r.decisionNote ?? '' }],
    details: r => [...r.lines as [string, string][], ['State', r.status], ['Decided by', r.decidedBy ?? ''], ['Reply', r.decisionNote ?? '']],
    fields: this.fields,
    model: () => ({
      kind: 'Loan', amount: null, months: null, date: today(), hours: null, method: 'Bank', currency: this.options.currencies[0] ?? '', bankId: this.options.banks[0]?.id ?? '',
      branchCode: '', accountNumber: '', accountName: '', phone: '', email: '', address: '', reason: '',
    }),
    save: m => {
      const { kind, ...values } = m;
      // send only what belongs to this kind of request
      const details = Object.fromEntries(this.fields.filter(f => f.key !== 'kind' && (f.show?.(m, false) ?? true)).map(f => [f.key, values[f.key] === '' ? null : values[f.key]]));
      return this.api.post('self/requests', { kind, details });
    },
    canCreate: true,
    canEdit: () => false,
    actions: [{ label: 'Withdraw', icon: 'close', show: r => r.status === 'Pending', run: r => this.withdraw(r) }],
  };

  async withdraw(r: StaffRequest): Promise<void> {
    if (!await this.dialog.confirm(`Withdraw this request: ${r.summary}?`, 'Withdraw')) return;
    if (await this.list().state.run(() => this.api.post(`self/requests/${r.id}/cancel`, {}))) await this.list().reload();
  }
}
