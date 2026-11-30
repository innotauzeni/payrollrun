import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { Picker, pickerOptions, today } from '../core/leave.models';
import { Currency, EmployeeOptions, PayGroup } from '../core/payroll.models';
import { RunListItem } from '../core/run.models';
import { DialogService } from '../shared/dialog.component';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';

interface Row { employeeId: string; employeeNumber: string; employeeName: string; oldAmount?: number; newAmount?: number; backpay: number; skipped?: string }

@Component({
  selector: 'app-increases',
  imports: [DecimalPipe, FormsModule, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Pay increases" icon="money" subtitle="Change basic pay and work out backpay for periods already paid" />
    <app-messages [state]="state" />
    <form class="card mb-5 grid gap-4 sm:grid-cols-2 xl:grid-cols-3" (ngSubmit)="preview()" (input)="rows.set(null)" (change)="rows.set(null)">
      <label><span class="label">Who</span>
        <select class="input" name="who" [(ngModel)]="who"><option value="group">Everyone in a pay group</option><option value="one">One employee</option></select></label>
      @if (who === 'group') {
        <label><span class="label">Pay group</span><select class="input" name="payGroupId" [(ngModel)]="payGroupId">@for (g of groups(); track g.id) { <option [value]="g.id">{{ g.name }}</option> }</select></label>
        <label><span class="label">Increase %</span><input class="input" type="number" step="0.01" min="0" name="value" [(ngModel)]="value"></label>
      } @else {
        <label><span class="label">Employee</span><select class="input" name="employeeId" [(ngModel)]="employeeId">@for (o of employees(); track o.value) { <option [value]="o.value">{{ o.label }}</option> }</select></label>
        <div class="grid grid-cols-2 gap-2">
          <label><span class="label">Change by</span><select class="input" name="mode" [(ngModel)]="mode"><option value="Percent">Percentage</option><option value="NewAmount">New amount</option></select></label>
          <label><span class="label">{{ mode === 'Percent' ? 'Increase %' : 'New basic' }}</span><input class="input" type="number" step="0.01" min="0" name="value" [(ngModel)]="value"></label>
        </div>
      }
      <label><span class="label">Currency</span><select class="input" name="currency" [(ngModel)]="currency">@for (c of currencies(); track c.id) { <option [value]="c.code">{{ c.code }}</option> }</select></label>
      <label><span class="label">Applies from</span><input class="input" type="date" name="effectiveDate" [(ngModel)]="effectiveDate"></label>
      <label><span class="label">Pay the backpay in (draft run)</span>
        <select class="input" name="runId" [(ngModel)]="runId"><option value="">Do not add backpay</option>
          @for (r of drafts(); track r.id) { <option [value]="r.id">{{ r.payGroup }} {{ r.year }} / {{ r.number }}</option> }</select></label>
      <div class="flex justify-end gap-2 sm:col-span-2 xl:col-span-3">
        <button class="btn-light" [disabled]="state.busy() || !value || !currency">Preview</button>
        <button type="button" class="btn" [disabled]="state.busy() || !changes()" (click)="apply()"><app-icon name="check" [size]="16" />Apply to {{ changes() }}</button>
      </div>
    </form>

    @if (rows(); as list) {
      <div class="card overflow-x-auto !p-0">
        <table class="table">
          <thead><tr><th>Employee</th><th class="num">Current basic</th><th class="num">New basic</th><th class="num">Backpay</th><th>Note</th></tr></thead>
          <tbody>
            @for (r of list; track r.employeeId) {
              <tr><td><span class="font-medium">{{ r.employeeName }}</span><span class="block text-xs muted">{{ r.employeeNumber }}</span></td>
                <td class="num">{{ r.oldAmount | number: '1.2-2' }}</td><td class="num font-semibold">{{ r.newAmount | number: '1.2-2' }}</td>
                <td class="num">{{ r.backpay ? (r.backpay | number: '1.2-2') : '' }}</td><td>@if (r.skipped) { <span class="badge badge-warn">{{ r.skipped }}</span> }</td></tr>
            }
          </tbody>
        </table>
      </div>
    }
  `,
})
export class IncreasesComponent {
  private api = inject(Api);
  private dialog = inject(DialogService);
  readonly state = new PageState();
  readonly groups = signal<PayGroup[]>([]);
  readonly currencies = signal<Currency[]>([]);
  readonly employees = signal<{ value: string; label: string }[]>([]);
  readonly drafts = signal<RunListItem[]>([]);
  readonly rows = signal<Row[] | null>(null);
  who = 'group';
  payGroupId = '';
  employeeId = '';
  mode = 'Percent';
  value: number | null = null;
  currency = '';
  effectiveDate = today();
  runId = '';

  constructor() {
    void this.state.run(async () => {
      const options = await this.api.get<EmployeeOptions>('employees/options');
      this.groups.set(options.payGroups.filter(g => g.isActive));
      this.currencies.set(options.currencies.filter(c => c.isActive));
      this.payGroupId = this.groups()[0]?.id ?? '';
      this.currency = this.currencies()[0]?.code ?? '';
      this.employees.set(pickerOptions(await this.api.get<Picker[]>('pay-changes/employees')));
      await this.loadDrafts();
    });
  }

  /** People who would actually get a new amount. */
  changes(): number { return this.rows()?.filter(r => r.newAmount != null).length ?? 0; }

  async preview(): Promise<void> {
    await this.state.run(async () => this.rows.set(await this.api.post<Row[]>('pay-changes/increase/preview', this.body())));
  }

  async apply(): Promise<void> {
    const backpay = this.rows()!.reduce((sum, r) => sum + r.backpay, 0);
    const note = backpay && !this.runId ? ' The backpay will not be added to any run.' : '';
    if (!await this.dialog.confirm(`Change the basic pay of ${this.changes()} employee(s)?${note}`, 'Apply')) return;
    await this.state.run(async () => this.rows.set(await this.api.post<Row[]>('pay-changes/increase', this.body())), 'Pay changed. Calculate any draft run again.');
    this.value = null;
  }

  private body() {
    const one = this.who === 'one';
    return {
      employeeId: one ? this.employeeId || null : null, payGroupId: one ? null : this.payGroupId || null, currency: this.currency,
      mode: one ? this.mode : 'Percent', value: this.value, effectiveDate: this.effectiveDate, runId: this.runId || null,
    };
  }

  private async loadDrafts(): Promise<void> {
    const year = new Date().getFullYear();
    const runs = (await Promise.all([year - 1, year, year + 1].map(y => this.api.get<RunListItem[]>('payroll-runs', { year: y })))).flat();
    this.drafts.set(runs.filter(r => r.status === 'Draft'));
  }
}
