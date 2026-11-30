import { Component, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Picker, pickerOptions } from '../core/leave.models';
import { amount, Opening, OpeningImport } from '../core/saas.models';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';
import { Field, Resource, ResourceListComponent } from '../shared/resource-list.component';

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const money = (key: string, label: string, hint?: string): Field => ({ key, label, type: 'number', hint });

@Component({
  selector: 'app-opening',
  imports: [FormsModule, IconComponent, MessagesComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Opening balances" icon="upload" subtitle="Bring in pay, leave and loans from your earlier system">
      <label class="flex items-center gap-2 text-sm">Tax year <input class="input !w-24" type="number" name="year" min="2000" max="2100" [(ngModel)]="year" (change)="reload()"></label>
    </app-page-header>

    @if (canImport) {
      <section class="card mb-5">
        <h2 class="mb-1 font-semibold">Import from Excel</h2>
        <p class="mb-3 text-sm muted">Add or import your employees first. Then fill in the template with pay so far this year, leave balances and loans still owed.</p>
        <app-messages [state]="state" />
        <div class="flex flex-wrap items-center gap-3">
          <button type="button" class="btn-light" (click)="template()"><app-icon name="download" [size]="16" />Template</button>
          <input type="file" accept=".xlsx" class="min-w-0 text-sm" aria-label="Filled-in file" (change)="pick($event)">
          <button type="button" class="btn-light" [disabled]="state.busy() || !file()" (click)="run(true)">Check the file</button>
          <button type="button" class="btn" [disabled]="state.busy() || !ready()" (click)="run(false)"><app-icon name="upload" [size]="16" />Import</button>
        </div>
        @if (result(); as r) {
          @if (r.errors.length) {
            <p class="error mt-4">Nothing was imported. Fix these and check again.</p>
            <div class="mt-2 overflow-x-auto"><table class="table"><thead><tr><th>Sheet</th><th>Row</th><th>Column</th><th>Problem</th></tr></thead>
              <tbody>@for (e of r.errors; track $index) { <tr><td>{{ e.sheet }}</td><td>{{ e.row }}</td><td>{{ e.column }}</td><td>{{ e.message }}</td></tr> }</tbody></table></div>
          } @else {
            <p class="mt-4 text-sm font-medium">{{ r.imported ? 'Imported' : 'Ready to import' }}: {{ r.payRows }} pay rows, {{ r.leaveBalances }} leave balances, {{ r.loans }} loans.</p>
          }
        }
      </section>
    }

    <h2 class="mb-2 font-semibold">Pay brought forward</h2>
    <p class="mb-3 text-sm muted">Counts toward the yearly bonus and pension limits, and appears on the annual return and tax statements.</p>
    <app-resource-list [config]="config" />
  `,
})
export class OpeningComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  private list = viewChild.required(ResourceListComponent<Opening>);
  private employees: Picker[] = [];
  private currencies: string[] = [];
  readonly canImport = this.auth.can('pay.manage') && this.auth.can('leave.manage');
  readonly state = new PageState();
  readonly file = signal<File | null>(null);
  readonly result = signal<OpeningImport | null>(null);
  year = new Date().getFullYear();

  readonly config: Resource<Opening> = {
    singular: 'Opening figure',
    load: async () => {
      const [employees, options] = await Promise.all([this.api.get<Picker[]>('pay-changes/employees'), this.api.get<{ code: string; isActive: boolean }[]>('setup/currencies')]);
      this.employees = employees;
      this.currencies = options.filter(c => c.isActive).map(c => c.code);
      return this.api.get<Opening[]>('opening', { year: this.year });
    },
    id: o => o.id,
    title: o => o.employeeName,
    subtitle: o => `${o.employeeNumber} · January to ${MONTHS[o.throughMonth - 1]} ${o.year}`,
    columns: [
      { label: 'Currency', value: o => o.currency }, { label: 'Gross', value: o => amount(o.gross) },
      { label: 'Tax', value: o => amount(o.paye + o.aidsLevy) }, { label: 'Through', value: o => MONTHS[o.throughMonth - 1] },
    ],
    details: o => [['Employee', `${o.employeeName} (${o.employeeNumber})`], ['Covers', `January to ${MONTHS[o.throughMonth - 1]} ${o.year}`], ['Currency', o.currency],
      ['Gross pay', amount(o.gross)], ['Benefits', amount(o.benefits)], ['Taxable income', amount(o.taxable)], ['NSSA employee', amount(o.nssaEmployee)],
      ['PAYE', amount(o.paye)], ['AIDS levy', amount(o.aidsLevy)], ['Bonus exemption used', amount(o.bonusExempt)], ['Pension deducted', amount(o.pensionDeducted)]],
    fields: [
      { key: 'employeeId', label: 'Employee', type: 'select', required: true, wide: true, options: () => pickerOptions(this.employees) },
      { key: 'year', label: 'Tax year', type: 'number', required: true },
      { key: 'throughMonth', label: 'Covers January to', type: 'select', required: true, options: () => MONTHS.map((label, i) => ({ value: String(i + 1), label })) },
      { key: 'currency', label: 'Currency', type: 'select', required: true, options: () => this.currencies.map(c => ({ value: c, label: c })) },
      money('gross', 'Gross pay'), money('benefits', 'Benefits'), money('taxable', 'Taxable income'), money('nssaEmployee', 'NSSA employee'),
      money('paye', 'PAYE'), money('aidsLevy', 'AIDS levy'),
      money('bonusExempt', 'Bonus exemption used', 'Base currency row only'), money('pensionDeducted', 'Pension deducted', 'Base currency row only'),
    ],
    model: o => ({
      employeeId: o?.employeeId ?? this.employees[0]?.id ?? '', year: o?.year ?? this.year, throughMonth: String(o?.throughMonth ?? 1), currency: o?.currency ?? this.currencies[0] ?? 'USD',
      gross: o?.gross ?? 0, benefits: o?.benefits ?? 0, taxable: o?.taxable ?? 0, nssaEmployee: o?.nssaEmployee ?? 0, paye: o?.paye ?? 0, aidsLevy: o?.aidsLevy ?? 0,
      bonusExempt: o?.bonusExempt ?? 0, pensionDeducted: o?.pensionDeducted ?? 0,
    }),
    save: (m, o) => {
      const body: Record<string, unknown> = { ...m, throughMonth: Number(m['throughMonth']) };
      for (const key of ['gross', 'benefits', 'taxable', 'nssaEmployee', 'paye', 'aidsLevy', 'bonusExempt', 'pensionDeducted']) body[key] = m[key] || 0;
      return o ? this.api.put(`opening/${o.id}`, body) : this.api.post('opening', body);
    },
    remove: o => this.api.delete(`opening/${o.id}`),
    canCreate: this.auth.can('pay.manage'),
    canEdit: () => this.auth.can('pay.manage'),
    canDelete: () => this.auth.can('pay.manage'),
  };

  reload(): void { void this.list().reload(); }

  pick(event: Event): void {
    this.file.set((event.target as HTMLInputElement).files?.[0] ?? null);
    this.result.set(null);
  }

  /** Importing is offered only after the same file passed the check. */
  ready(): boolean { const r = this.result(); return !!r && !r.imported && !r.errors.length; }

  async template(): Promise<void> { await this.state.run(() => this.api.download('opening/template', 'opening-balances.xlsx')); }

  async run(checkOnly: boolean): Promise<void> {
    const form = new FormData();
    form.append('file', this.file()!);
    this.result.set(null);
    await this.state.run(async () => this.result.set(await this.api.upload<OpeningImport>(`opening/import?checkOnly=${checkOnly}`, form)));
    if (this.result()?.imported) await this.list().reload();
  }
}
