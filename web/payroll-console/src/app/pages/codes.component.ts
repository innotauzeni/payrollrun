import { Component, inject } from '@angular/core';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { CALC_METHODS, CODE_TYPES, TREATMENTS, TransactionCode, words } from '../core/payroll.models';
import { PageHeaderComponent } from '../shared/page-header.component';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

const FLAGS = [
  { key: 'taxable', label: 'Taxable' }, { key: 'pensionable', label: 'Pensionable' }, { key: 'nssaApplicable', label: 'Counts for NSSA' },
  { key: 'levyApplicable', label: 'Counts for levies' }, { key: 'prorated', label: 'Prorated' },
] as const;
const options = (values: readonly string[]) => () => values.map(v => ({ value: v, label: words(v) }));
const applies = (c: TransactionCode) =>
  [...FLAGS.filter(f => c[f.key]).map(f => f.label), ...(c.taxTreatment === 'Normal' ? [] : [words(c.taxTreatment)])].join(', ');

@Component({
  selector: 'app-codes',
  imports: [PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Earnings and deductions" icon="list" subtitle="Codes used on payslips" />
    <app-resource-list [config]="config" />
  `,
})
export class CodesComponent {
  private api = inject(Api);
  private manage = inject(AuthService).can('setup.manage');

  readonly config: Resource<TransactionCode> = {
    singular: 'Code',
    load: () => this.api.get<TransactionCode[]>('transaction-codes'),
    id: c => c.id,
    title: c => c.name,
    subtitle: c => c.code,
    active: c => c.isActive,
    tags: c => [c.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Inactive', tone: 'badge-off' },
      ...(c.isSystem ? [{ text: 'Built in', tone: 'badge-info' as const }] : [])],
    columns: [
      { label: 'Type', value: c => words(c.type) },
      { label: 'Calculated as', value: c => words(c.method) },
      { label: 'Applies', value: applies },
      { label: 'Status', value: c => c.isActive ? 'Active' : 'Inactive' },
    ],
    details: c => [['Code', c.code], ['Name', c.name], ['Type', words(c.type)], ['Calculated as', words(c.method)], ['Special tax treatment', words(c.taxTreatment)],
      ...FLAGS.map(f => [f.label, c[f.key] ? 'Yes' : 'No'] as [string, string]), ['Ledger account', c.glAccount ?? '']],
    fields: [
      { key: 'code', label: 'Code', required: true, max: 20, locked: m => m['isSystem'] },
      { key: 'name', label: 'Name', required: true, max: 200 },
      { key: 'type', label: 'Type', type: 'select', options: options(CODE_TYPES), locked: m => m['isSystem'] },
      { key: 'method', label: 'Calculated as', type: 'select', options: options(CALC_METHODS), locked: m => m['isSystem'] },
      { key: 'taxTreatment', label: 'Special tax treatment', type: 'select', options: options(TREATMENTS), locked: m => m['isSystem'] },
      { key: 'glAccount', label: 'Ledger account', max: 50 },
      ...FLAGS.map(f => ({ key: f.key, label: f.label, type: 'checkbox' as const })),
      { key: 'isActive', label: 'Active', type: 'checkbox', locked: m => m['isSystem'] },
    ],
    model: c => c ? { ...c, glAccount: c.glAccount ?? '' } : {
      code: '', name: '', type: 'Earning', method: 'FixedAmount', taxable: false, pensionable: false, nssaApplicable: false, levyApplicable: false,
      prorated: false, glAccount: '', isSystem: false, isActive: true, taxTreatment: 'Normal',
    },
    save: (m, c) => c ? this.api.put(`transaction-codes/${c.id}`, m) : this.api.post('transaction-codes', m),
    remove: c => this.api.delete(`transaction-codes/${c.id}`),
    canCreate: this.manage,
    canEdit: () => this.manage,
    canDelete: c => this.manage && !c.isSystem,
  };
}
