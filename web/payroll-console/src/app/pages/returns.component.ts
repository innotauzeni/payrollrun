import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';

interface Column { field: string; header: string }
interface ReturnData { title: string; currency?: string; currencies: string[]; columns: Column[]; rows: { employeeId: string; cells: string[] }[]; totals: string[]; warnings: string[] }

const KINDS = [
  { id: 'Paye', label: 'PAYE (ZIMRA)' }, { id: 'Nssa', label: 'NSSA' }, { id: 'Levies', label: 'ZIMDEF and standards' }, { id: 'Annual', label: 'Annual and tax statements' },
];
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

@Component({
  selector: 'app-returns',
  imports: [FormsModule, DrawerComponent, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Statutory returns" icon="download" subtitle="Figures from approved payroll, by pay date">
      @if (auth.can('returns.manage')) { <button type="button" class="btn-light" (click)="editColumns()"><app-icon name="settings" [size]="16" />Columns</button> }
      @if (kind === 'Annual') { <button type="button" class="btn-light" [disabled]="!data()?.rows?.length || state.busy()" (click)="statements()"><app-icon name="download" [size]="16" />All tax statements (PDF)</button> }
      <button type="button" class="btn" [disabled]="!data()?.rows?.length || state.busy()" (click)="csv()"><app-icon name="download" [size]="16" />Download CSV</button>
    </app-page-header>

    <div class="mb-4 flex gap-2 overflow-x-auto pb-1" role="group" aria-label="Return">
      @for (k of kinds; track k.id) { <button type="button" class="shrink-0" [class.btn]="kind === k.id" [class.btn-light]="kind !== k.id" [attr.aria-pressed]="kind === k.id" (click)="pick(k.id)">{{ k.label }}</button> }
    </div>
    <div class="card mb-4 flex flex-wrap items-end gap-3 !py-4">
      <label class="w-28"><span class="label">Year</span><input class="input" type="number" name="year" [(ngModel)]="year" (change)="load()" min="2000" max="2100"></label>
      @if (kind !== 'Annual') {
        <label class="w-40"><span class="label">Month</span>
          <select class="input" name="month" [(ngModel)]="month" (ngModelChange)="load()">@for (m of months; track $index) { <option [ngValue]="$index + 1">{{ m }}</option> }</select></label>
      }
      @if ((data()?.currencies?.length ?? 0) > 1) {
        <label class="w-28"><span class="label">Currency</span>
          <select class="input" name="currency" [(ngModel)]="currency" (ngModelChange)="load()">@for (c of data()!.currencies; track c) { <option [value]="c">{{ c }}</option> }</select></label>
      }
      <p class="ml-auto max-w-md text-xs muted">These are working schedules. Match the columns to the current official template before filing.</p>
    </div>

    <app-messages [state]="state" />
    @if (data(); as d) {
      @if (d.warnings.length) { <ul class="warn mb-4 list-inside list-disc">@for (w of d.warnings; track w) { <li>{{ w }}</li> }</ul> }
      <div class="card !p-0">
        <div class="flex flex-wrap items-center justify-between gap-2 border-b border-slate-200 p-4 dark:border-slate-800">
          <h2 class="font-semibold">{{ d.title }} @if (d.currency) { <span class="badge badge-info ml-1">{{ d.currency }}</span> }</h2>
          <span class="text-sm muted">{{ d.rows.length }} employees</span>
        </div>
        <div class="overflow-x-auto">
          <table class="table">
            <thead><tr>@for (c of d.columns; track $index) { <th>{{ c.header }}</th> }@if (kind === 'Annual') { <th><span class="sr-only">Statement</span></th> }</tr></thead>
            <tbody>
              @for (r of d.rows; track r.employeeId) {
                <tr>@for (cell of r.cells; track $index) { <td class="whitespace-nowrap tabular-nums">{{ cell }}</td> }
                  @if (kind === 'Annual') { <td><button type="button" class="icon-btn" title="Tax statement" aria-label="Tax statement" (click)="statements(r.employeeId)"><app-icon name="download" /></button></td> }</tr>
              } @empty { <tr><td [attr.colspan]="d.columns.length + 1" class="!py-12 text-center muted">Nothing for this period.</td></tr> }
              @if (d.rows.length) { <tr class="font-semibold">@for (t of d.totals; track $index) { <td class="whitespace-nowrap tabular-nums">{{ $index === 0 && !t ? 'Total' : t }}</td> }@if (kind === 'Annual') { <td></td> }</tr> }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (columns(); as list) {
      <app-drawer heading="Columns" subtitle="Order and headings of the table and CSV file" (closed)="columns.set(null)">
        <p class="mb-3 text-sm muted">Rename, reorder, remove or add columns to match the official template. A blank column stays empty.</p>
        <ul class="space-y-2">
          @for (c of list; track c; let i = $index; let first = $first; let last = $last) {
            <li class="flex items-center gap-2 rounded-xl border border-slate-200 p-2 dark:border-slate-800">
              <div class="min-w-0 flex-1">
                <input class="input" [attr.aria-label]="'Heading of column ' + (i + 1)" [(ngModel)]="c.header" [name]="'header' + i" maxlength="100">
                <p class="mt-1 truncate text-xs muted">{{ source(c.field) }}</p>
              </div>
              <button type="button" class="icon-btn" aria-label="Move up" [disabled]="first" (click)="move(i, -1)">↑</button>
              <button type="button" class="icon-btn" aria-label="Move down" [disabled]="last" (click)="move(i, 1)">↓</button>
              <button type="button" class="icon-btn" aria-label="Remove column" (click)="drop(i)"><app-icon name="trash" /></button>
            </li>
          }
        </ul>
        <label class="mt-4 block"><span class="label">Add a column</span>
          <select class="input" name="add" (change)="add($any($event.target))">
            <option value="-">Choose…</option><option value="">Blank column</option>
            @for (a of available(); track a.field) { <option [value]="a.field">{{ a.header }}</option> }
          </select></label>
        <button footer type="button" class="btn-light mr-auto" (click)="save([])">Standard columns</button>
        <button footer type="button" class="btn-light" (click)="columns.set(null)">Cancel</button>
        <button footer type="button" class="btn" [disabled]="!list.length || state.busy()" (click)="save(list)">Save columns</button>
      </app-drawer>
    }
  `,
})
export class ReturnsComponent {
  private api = inject(Api);
  readonly auth = inject(AuthService);
  readonly kinds = KINDS;
  readonly months = MONTHS;
  readonly state = new PageState();
  readonly data = signal<ReturnData | null>(null);
  readonly columns = signal<Column[] | null>(null);
  readonly available = signal<Column[]>([]);
  kind = 'Paye';
  year = new Date().getFullYear();
  month = new Date().getMonth() + 1;
  currency = '';

  constructor() { void this.load(); }

  async pick(kind: string): Promise<void> { this.kind = kind; this.data.set(null); await this.load(); }

  async load(): Promise<void> {
    const asked = `${this.kind}|${this.year}|${this.month}|${this.currency}`;
    await this.state.run(async () => {
      const result = await this.api.get<ReturnData>(`returns/${this.kind}`, this.query());
      if (asked !== `${this.kind}|${this.year}|${this.month}|${this.currency}`) return;
      this.data.set(result);
      // a currency chosen for another period may not exist in this one
      if (this.currency && result.currencies.length && !result.currencies.includes(this.currency)) { this.currency = ''; void this.load(); }
      else this.currency = result.currency ?? '';
    });
  }

  async csv(): Promise<void> {
    const q = new URLSearchParams(Object.entries(this.query()).map(([k, v]) => [k, String(v)])).toString();
    await this.state.run(() => this.api.download(`returns/${this.kind}/csv?${q}`, `${this.kind.toLowerCase()}-${this.year}.csv`));
  }

  async statements(employeeId?: string): Promise<void> {
    await this.state.run(() => this.api.download(`returns/certificates?year=${this.year}${employeeId ? '&employeeId=' + employeeId : ''}`, `tax-statement-${this.year}.pdf`));
  }

  async editColumns(): Promise<void> {
    await this.state.run(async () => {
      const layout = await this.api.get<{ columns: Column[]; available: Column[] }>(`returns/${this.kind}/columns`);
      this.available.set(layout.available);
      this.columns.set(layout.columns.map(c => ({ ...c })));
    });
  }

  source(field: string): string { return field ? 'Shows: ' + (this.available().find(a => a.field === field)?.header ?? field) : 'Blank column'; }

  move(index: number, by: number): void {
    const list = [...this.columns()!];
    [list[index], list[index + by]] = [list[index + by], list[index]];
    this.columns.set(list);
  }

  drop(index: number): void { this.columns.set(this.columns()!.filter((_, i) => i !== index)); }

  add(select: HTMLSelectElement): void {
    const field = select.value;
    if (field === '-') return;
    this.columns.set([...this.columns()!, { field, header: this.available().find(a => a.field === field)?.header ?? 'Blank' }]);
    select.value = '-';
  }

  async save(columns: Column[]): Promise<void> {
    const ok = await this.state.run(() => this.api.put(`returns/${this.kind}/columns`, columns), 'Columns saved.');
    if (!ok) return;
    this.columns.set(null);
    await this.load();
  }

  private query(): Record<string, string | number> {
    return { year: this.year, ...(this.kind === 'Annual' ? {} : { month: this.month }), ...(this.currency ? { currency: this.currency } : {}) };
  }
}
