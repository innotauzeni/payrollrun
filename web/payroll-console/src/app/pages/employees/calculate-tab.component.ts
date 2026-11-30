import { DecimalPipe } from '@angular/common';
import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { Calculation, EmployeeOptions, PayLine, PayPeriod, RecurringItem, words } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-calculate-tab',
  imports: [FormsModule, MessagesComponent, DecimalPipe],
  template: `
    <app-messages [state]="state" />
    <form class="card mb-4 flex flex-wrap items-end gap-3" (ngSubmit)="calculate()">
      <label class="w-28"><span class="label">Year</span><input class="input" type="number" name="year" [ngModel]="year" (ngModelChange)="changeYear($event)" min="2000" max="2100"></label>
      <label class="min-w-56"><span class="label">Pay period</span>
        <select class="input" name="periodId" [(ngModel)]="periodId" (ngModelChange)="result.set(null)">
          @for (p of periods(); track p.id) { <option [value]="p.id">{{ p.number }}: {{ p.startDate }} to {{ p.endDate }}</option> }
        </select>
      </label>
      @for (i of unitItems(); track i.id) {
        <label class="w-36"><span class="label">Units of {{ i.code }} ({{ i.currency }})</span><input class="input" type="number" step="0.01" min="0" [name]="'units' + i.id" [(ngModel)]="units[i.id]"></label>
      }
      <button class="btn" [disabled]="state.busy() || !periodId">Calculate</button>
      @if (!periods().length && !state.busy()) { <p class="w-full text-sm muted">No periods for this year. Create them under Company setup.</p> }
      <p class="w-full text-xs muted">A preview only. Nothing is saved or paid.</p>
    </form>

    <form class="card mb-4 flex flex-wrap items-end gap-3" (ngSubmit)="grossUp()">
      <p class="w-full text-sm font-semibold">Gross-up: which basic pay gives a wanted net pay?</p>
      <label class="w-28"><span class="label">Currency</span><select class="input" name="grossCurrency" [(ngModel)]="grossCurrency">@for (c of options().currencies; track c.id) { @if (c.isActive) { <option [value]="c.code">{{ c.code }}</option> } }</select></label>
      <label class="w-40"><span class="label">Wanted net pay</span><input class="input" type="number" step="0.01" min="0" name="targetNet" [(ngModel)]="targetNet"></label>
      <button class="btn-light" [disabled]="state.busy() || !periodId || !targetNet">Work out basic</button>
      @if (gross(); as g) { <p class="ok">Basic {{ grossCurrency }} {{ g.basic | number: '1.2-2' }} gives net {{ g.net | number: '1.2-2' }} in the chosen period. Nothing was changed.</p> }
    </form>

    @if (result(); as r) {
      @if (r.result.warnings.length) {
        <ul class="error mb-4 list-inside list-disc">@for (w of r.result.warnings; track $index) { <li>{{ w }}</li> }</ul>
      }
      <div class="grid gap-4 xl:grid-cols-2">
        @for (t of r.result.totals; track t.currency) {
          <div class="card">
            <div class="mb-2 flex items-baseline justify-between">
              <h2 class="font-semibold">{{ t.currency }}</h2>
              <p class="text-lg font-semibold">Net pay {{ t.netPay | number: '1.2-2' }}</p>
            </div>
            <table class="table">
              <tbody>
                @for (group of groups; track group.type) {
                  @if (lines(r, t.currency, group.type).length) {
                    <tr><th colspan="2">{{ group.label }}</th></tr>
                    @for (l of lines(r, t.currency, group.type); track $index) {
                      <tr><td>{{ l.name }}</td><td class="text-right">{{ l.amount | number: '1.2-2' }}</td></tr>
                    }
                  }
                }
              </tbody>
            </table>
            <p class="mt-2 text-sm muted">Taxable income {{ t.taxableIncome | number: '1.2-2' }}. Total deductions {{ t.deductions | number: '1.2-2' }}. Employer contributions {{ t.employerCost | number: '1.2-2' }}.</p>
          </div>
        }
      </div>
      <details class="card mt-4">
        <summary class="cursor-pointer font-semibold">How this was worked out</summary>
        <p class="my-2 text-sm muted">{{ r.ruleSetName }} · pay date {{ r.payDate }}</p>
        <ol class="list-inside list-decimal space-y-1 text-sm">@for (step of r.result.trace; track $index) { <li>{{ step }}</li> }</ol>
      </details>
    }
  `,
})
export class CalculateTabComponent implements OnInit {
  private api = inject(Api);
  readonly employeeId = input.required<string>();
  readonly payGroupId = input.required<string>();
  readonly options = input.required<EmployeeOptions>();
  readonly state = new PageState();
  readonly periods = signal<PayPeriod[]>([]);
  readonly unitItems = signal<RecurringItem[]>([]);
  readonly result = signal<Calculation | null>(null);
  readonly words = words;
  readonly groups = [
    { type: 'Earning', label: 'Earnings' }, { type: 'Benefit', label: 'Benefits (taxed, not paid out)' },
    { type: 'Deduction', label: 'Deductions' }, { type: 'EmployerContribution', label: 'Paid by the employer' },
  ];
  readonly gross = signal<{ basic: number; net: number } | null>(null);
  grossCurrency = 'USD';
  targetNet: number | null = null;
  year = new Date().getFullYear();
  periodId = '';
  units: Record<string, number | null> = {};

  ngOnInit(): void {
    void this.state.run(async () => {
      const items = await this.api.get<RecurringItem[]>(`employees/${this.employeeId()}/items`);
      this.unitItems.set(items.filter(i => i.method === 'RateTimesUnits'));
      await this.loadPeriods();
    });
  }

  lines(r: Calculation, currency: string, type: string): PayLine[] { return r.result.lines.filter(l => l.currency === currency && l.type === type); }

  async changeYear(year: number): Promise<void> {
    this.year = year;
    this.periods.set([]);
    this.periodId = '';
    this.result.set(null);
    if (year >= 2000 && year <= 2100) await this.state.run(() => this.loadPeriods());
  }

  async grossUp(): Promise<void> {
    this.gross.set(null);
    await this.state.run(async () => this.gross.set(await this.api.post<{ basic: number; net: number }>(`pay-changes/${this.employeeId()}/gross-up`,
      { payPeriodId: this.periodId, currency: this.grossCurrency, targetNet: this.targetNet })));
  }

  async calculate(): Promise<void> {
    const units = Object.fromEntries(Object.entries(this.units).filter(([, v]) => v !== null && v !== undefined));
    this.result.set(null);
    await this.state.run(async () => this.result.set(await this.api.post<Calculation>(`employees/${this.employeeId()}/calculate`, { payPeriodId: this.periodId, units })));
  }

  private async loadPeriods(): Promise<void> {
    const year = this.year;
    const periods = await this.api.get<PayPeriod[]>(`setup/pay-groups/${this.payGroupId()}/periods/${year}`);
    if (year !== this.year) return;
    this.periods.set(periods);
    const today = new Date().toISOString().slice(0, 10);
    this.periodId = (periods.find(p => p.startDate <= today && p.endDate >= today) ?? periods[0])?.id ?? '';
  }
}
