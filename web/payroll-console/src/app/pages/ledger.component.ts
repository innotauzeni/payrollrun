import { Component, inject } from '@angular/core';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { words } from '../core/payroll.models';
import { PageHeaderComponent } from '../shared/page-header.component';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

interface LedgerCode {
  code: string; name: string; type: string; debitAccount?: string; creditAccount?: string; needsDebit: boolean; needsCredit: boolean;
}

const done = (c: LedgerCode) => (!c.needsDebit || !!c.debitAccount) && (!c.needsCredit || !!c.creditAccount);

@Component({
  selector: 'app-ledger',
  imports: [PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Ledger accounts" icon="list" subtitle="Where each payslip code is posted in your accounts" />
    <p class="card mb-4 !py-3 text-sm muted">Earnings are an expense owed as net pay. Deductions move from net pay to what you owe. Employer contributions are an expense and an amount owed. Download each journal from its payroll run.</p>
    <app-resource-list [config]="config" />
  `,
})
export class LedgerComponent {
  private api = inject(Api);
  private manage = inject(AuthService).can('ledger.manage');

  readonly config: Resource<LedgerCode> = {
    singular: 'Account mapping',
    load: () => this.api.get<LedgerCode[]>('ledger/mappings'),
    id: c => c.code,
    title: c => c.name,
    subtitle: c => c.code,
    tags: c => [done(c) ? { text: 'Set', tone: 'badge-on' } : { text: 'Missing', tone: 'badge-warn' }],
    columns: [
      { label: 'Type', value: c => words(c.type) },
      { label: 'Expense account (debit)', value: c => c.needsDebit ? c.debitAccount || 'Not set' : '' },
      { label: 'Owed or control (credit)', value: c => c.needsCredit ? c.creditAccount || 'Not set' : '' },
    ],
    details: c => [['Code', c.code], ['Name', c.name], ['Type', words(c.type)],
      ...(c.needsDebit ? [['Expense account (debit)', c.debitAccount ?? ''] as [string, string]] : []),
      ...(c.needsCredit ? [['Owed or control account (credit)', c.creditAccount ?? ''] as [string, string]] : [])],
    fields: [
      { key: 'debitAccount', label: 'Expense account (debit)', max: 50, wide: true, show: m => m['needsDebit'] },
      { key: 'creditAccount', label: 'Owed or control account (credit)', max: 50, wide: true, show: m => m['needsCredit'] },
    ],
    model: c => ({ debitAccount: c?.debitAccount ?? '', creditAccount: c?.creditAccount ?? '', needsDebit: c?.needsDebit, needsCredit: c?.needsCredit }),
    save: (m, c) => this.api.put(`ledger/mappings/${c!.code}`, { debitAccount: m['debitAccount'], creditAccount: m['creditAccount'] }),
    canEdit: () => this.manage,
  };
}
