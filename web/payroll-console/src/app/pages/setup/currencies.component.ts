import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { Currency, ExchangeRate } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

type CurrencyForm = Omit<Currency, 'id'> & { id: string | null };
import { DialogService } from '../../shared/dialog.component';

@Component({
  selector: 'app-currencies',
  imports: [FormsModule, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <div class="grid gap-4 xl:grid-cols-2">
      <div class="card">
        <div class="mb-3 flex items-center justify-between">
          <h2 class="font-semibold">Currencies</h2>
          @if (canEdit()) { <button type="button" class="btn" (click)="edit(null)">Add</button> }
        </div>
        @if (form(); as f) {
          <form class="mb-3 flex flex-wrap items-end gap-3 rounded-lg panel p-3" (ngSubmit)="save(f)">
            <label class="w-24"><span class="label">Code</span><input class="input" name="code" [(ngModel)]="f.code" [disabled]="!!f.id" maxlength="3" required></label>
            <label class="grow"><span class="label">Name</span><input class="input" name="name" [(ngModel)]="f.name" maxlength="100" required></label>
            <label class="flex items-center gap-2 pb-2 text-sm"><input type="checkbox" name="isBase" [(ngModel)]="f.isBase"> Base</label>
            <label class="flex items-center gap-2 pb-2 text-sm"><input type="checkbox" name="isActive" [(ngModel)]="f.isActive"> Active</label>
            <button type="button" class="btn-light" (click)="form.set(null)">Cancel</button>
            <button class="btn" [disabled]="state.busy()">Save</button>
          </form>
        }
        <table class="table">
          <thead><tr><th>Code</th><th>Name</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (c of currencies(); track c.id) {
              <tr>
                <td>{{ c.code }}@if (c.isBase) { <span class="badge badge-on ml-2">Base</span> }</td><td>{{ c.name }}</td>
                <td>{{ c.isActive ? 'Active' : 'Inactive' }}</td>
                <td class="text-right">@if (canEdit()) { <button type="button" class="btn-light" (click)="edit(c)">Edit</button> }</td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="card">
        <h2 class="mb-3 font-semibold">Exchange rates</h2>
        <p class="mb-3 text-sm muted">Units of the currency for one {{ base() }}.</p>
        @if (canEdit()) {
          <form class="mb-3 flex flex-wrap items-end gap-3 rounded-lg panel p-3" (ngSubmit)="saveRate()">
            <label><span class="label">Currency</span>
              <select class="input" name="currencyCode" [(ngModel)]="rate.currencyCode" required>
                @for (c of currencies(); track c.id) { @if (!c.isBase && c.isActive) { <option [value]="c.code">{{ c.code }}</option> } }
              </select>
            </label>
            <label><span class="label">From date</span><input class="input" type="date" name="effectiveDate" [(ngModel)]="rate.effectiveDate" required></label>
            <label class="w-32"><span class="label">Rate</span><input class="input" type="number" step="0.000001" min="0" name="rate" [(ngModel)]="rate.rate" required></label>
            <button class="btn" [disabled]="state.busy() || !rate.currencyCode || !rate.effectiveDate || !rate.rate">Save rate</button>
          </form>
        }
        <table class="table">
          <thead><tr><th>Date</th><th>Currency</th><th class="text-right">Rate</th><th></th></tr></thead>
          <tbody>
            @for (r of rates(); track r.id) {
              <tr><td>{{ r.effectiveDate }}</td><td>{{ r.currencyCode }}</td><td class="text-right">{{ r.rate }}</td>
                <td class="text-right">@if (canEdit()) { <button type="button" class="btn-light" (click)="remove(r)">Delete</button> }</td></tr>
            } @empty { <tr><td colspan="4" class="muted">No rates yet.</td></tr> }
          </tbody>
        </table>
      </div>
    </div>
  `,
})
export class CurrenciesComponent {
  private dialog = inject(DialogService);
  private api = inject(Api);
  readonly canEdit = input(false);
  readonly state = new PageState();
  readonly currencies = signal<Currency[]>([]);
  readonly rates = signal<ExchangeRate[]>([]);
  readonly form = signal<CurrencyForm | null>(null);
  rate = { currencyCode: '', effectiveDate: '', rate: null as number | null };

  constructor() { void this.state.run(() => this.load()); }

  base(): string { return this.currencies().find(c => c.isBase)?.code ?? 'base unit'; }

  edit(c: Currency | null): void { this.form.set(c ? { ...c } : { id: null, code: '', name: '', isBase: false, isActive: true }); }

  async save(f: CurrencyForm): Promise<void> {
    const body = { code: f.code, name: f.name, isBase: f.isBase, isActive: f.isActive };
    const ok = await this.state.run(async () => {
      await (f.id ? this.api.put(`setup/currencies/${f.id}`, body) : this.api.post('setup/currencies', body));
      await this.load();
    }, 'Saved.');
    if (ok) this.form.set(null);
  }

  async saveRate(): Promise<void> {
    await this.state.run(async () => {
      await this.api.post('setup/rates', this.rate);
      this.rate = { ...this.rate, rate: null };
      await this.load();
    }, 'Rate saved.');
  }

  async remove(r: ExchangeRate): Promise<void> {
    if (!await this.dialog.confirm(`Delete the ${r.currencyCode} rate of ${r.effectiveDate}?`)) return;
    await this.state.run(async () => {
      await this.api.delete(`setup/rates/${r.id}`);
      await this.load();
    }, 'Rate deleted.');
  }

  private async load(): Promise<void> {
    this.currencies.set(await this.api.get<Currency[]>('setup/currencies'));
    this.rates.set(await this.api.get<ExchangeRate[]>('setup/rates'));
  }
}
