import { DecimalPipe } from '@angular/common';
import { Component, inject, input, OnInit, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { Picker } from '../../core/leave.models';
import { Currency, EmployeeOptions, TransactionCode } from '../../core/payroll.models';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

interface OneOff { id: string; employeeNumber: string; employeeName: string; code: string; codeName: string; type: string; currency: string; amount: number; note?: string }

/** Amounts paid or deducted once, in this run only. */
@Component({
  selector: 'app-one-offs',
  imports: [DecimalPipe, FormsModule, IconComponent, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <form class="card mb-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-6" (ngSubmit)="add()">
      <label class="xl:col-span-2"><span class="label">Employee</span><select class="input" name="employeeId" [(ngModel)]="employeeId">@for (e of employees(); track e.id) { <option [value]="e.id">{{ e.name }} ({{ e.employeeNumber }})</option> }</select></label>
      <label><span class="label">Code</span><select class="input" name="codeId" [(ngModel)]="codeId">@for (c of codes(); track c.id) { <option [value]="c.id">{{ c.code }} — {{ c.name }}</option> }</select></label>
      <label><span class="label">Currency</span><select class="input" name="currency" [(ngModel)]="currency">@for (c of currencies(); track c.id) { <option [value]="c.code">{{ c.code }}</option> }</select></label>
      <label><span class="label">Amount</span><input class="input" type="number" step="0.01" min="0" name="amount" [(ngModel)]="amount"></label>
      <label><span class="label">Note</span><input class="input" name="note" maxlength="200" [(ngModel)]="note"></label>
      <div class="flex justify-end sm:col-span-2 xl:col-span-6"><button class="btn" [disabled]="state.busy() || !employeeId || !codeId || !currency || !amount"><app-icon name="plus" [size]="16" />Add to this run</button></div>
    </form>
    <div class="card overflow-x-auto !p-0">
      <table class="table">
        <thead><tr><th>Employee</th><th>Code</th><th>Note</th><th class="num">Amount</th><th></th></tr></thead>
        <tbody>
          @for (a of list(); track a.id) {
            <tr><td><span class="font-medium">{{ a.employeeName }}</span><span class="block text-xs muted">{{ a.employeeNumber }}</span></td><td>{{ a.codeName }}</td><td>{{ a.note }}</td>
              <td class="num">{{ a.currency }} {{ a.amount | number: '1.2-2' }}</td>
              <td class="text-right"><button type="button" class="icon-btn" aria-label="Remove" title="Remove" (click)="remove(a)"><app-icon name="trash" /></button></td></tr>
          } @empty { <tr><td colspan="5" class="!py-10 text-center muted">No one-off pay in this run. Use this for bonuses, backpay, notice pay and the like.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class OneOffsComponent implements OnInit {
  private api = inject(Api);
  readonly runId = input.required<string>();
  /** The run's figures are out of date. */
  readonly changed = output<void>();
  readonly state = new PageState();
  readonly list = signal<OneOff[]>([]);
  readonly employees = signal<Picker[]>([]);
  readonly codes = signal<TransactionCode[]>([]);
  readonly currencies = signal<Currency[]>([]);
  employeeId = '';
  codeId = '';
  currency = '';
  amount: number | null = null;
  note = '';

  ngOnInit(): void {
    void this.state.run(async () => {
      const options = await this.api.get<EmployeeOptions>('employees/options');
      this.codes.set(options.transactionCodes.filter(c => c.isActive));
      this.currencies.set(options.currencies.filter(c => c.isActive));
      this.currency = this.currencies()[0]?.code ?? '';
      this.employees.set(await this.api.get<Picker[]>('pay-changes/employees'));
      this.list.set(await this.api.get<OneOff[]>(this.url()));
    });
  }

  async add(): Promise<void> {
    if (!this.amount) return;
    const ok = await this.state.run(async () => this.list.set(await this.api.post<OneOff[]>(this.url(),
      { employeeId: this.employeeId, transactionCodeId: this.codeId, currency: this.currency, amount: this.amount, note: this.note })), 'Added. Calculate the run to apply it.');
    if (!ok) return;
    this.amount = null;
    this.note = '';
    this.changed.emit();
  }

  async remove(a: OneOff): Promise<void> {
    const ok = await this.state.run(async () => {
      await this.api.delete(`${this.url()}/${a.id}`);
      this.list.set(this.list().filter(x => x.id !== a.id));
    }, 'Removed. Calculate the run again.');
    if (ok) this.changed.emit();
  }

  private url(): string { return `payroll-runs/${this.runId()}/one-offs`; }
}
