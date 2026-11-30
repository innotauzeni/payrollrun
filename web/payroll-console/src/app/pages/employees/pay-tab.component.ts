import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { EmployeeOptions, RecurringItem, words } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

interface Form { id: string | null; transactionCodeId: string; currency: string; amount: number | null; rate: number | null; startDate: string; endDate: string }
import { DialogService } from '../../shared/dialog.component';

@Component({
  selector: 'app-pay-tab',
  imports: [FormsModule, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <div class="card">
      <div class="mb-3 flex items-center justify-between">
        <h2 class="font-semibold">Recurring pay, deductions and contributions</h2>
        @if (canEdit) { <button type="button" class="btn" (click)="edit(null)">Add item</button> }
      </div>
      @if (form(); as f) {
        <form class="mb-3 grid gap-3 rounded-lg panel p-3 sm:grid-cols-3" (ngSubmit)="save(f)">
          <label><span class="label">Code</span>
            <select class="input" name="transactionCodeId" [(ngModel)]="f.transactionCodeId" required>
              @for (c of options().transactionCodes; track c.id) { @if (c.isActive) { <option [value]="c.id">{{ c.code }} — {{ c.name }}</option> } }
            </select>
          </label>
          <label><span class="label">Currency</span>
            <select class="input" name="currency" [(ngModel)]="f.currency" required>
              @for (c of options().currencies; track c.id) { @if (c.isActive) { <option [value]="c.code">{{ c.code }}</option> } }
            </select>
          </label>
          @if (method(f) === 'FixedAmount') {
            <label><span class="label">Amount each period</span><input class="input" type="number" step="0.01" min="0" name="amount" [(ngModel)]="f.amount" required></label>
          } @else {
            <label><span class="label">{{ method(f) === 'PercentOfBasic' ? 'Percentage of basic' : 'Rate per unit' }}</span>
              <input class="input" type="number" step="0.0001" min="0" name="rate" [(ngModel)]="f.rate" required></label>
          }
          <label><span class="label">From</span><input class="input" type="date" name="startDate" [(ngModel)]="f.startDate" required></label>
          <label><span class="label">Until (optional)</span><input class="input" type="date" name="endDate" [(ngModel)]="f.endDate"></label>
          <div class="flex items-end justify-end gap-2">
            <button type="button" class="btn-light" (click)="form.set(null)">Cancel</button>
            <button class="btn" [disabled]="state.busy() || !f.transactionCodeId || !f.currency || !f.startDate">Save</button>
          </div>
        </form>
      }
      <div class="overflow-x-auto">
        <table class="table">
          <thead><tr><th>Code</th><th>Type</th><th>Currency</th><th class="text-right">Amount or rate</th><th>From</th><th>Until</th><th></th></tr></thead>
          <tbody>
            @for (i of items(); track i.id) {
              <tr>
                <td>{{ i.code }}<span class="block text-xs muted">{{ i.name }}</span></td><td>{{ words(i.type) }}</td><td>{{ i.currency }}</td>
                <td class="text-right">{{ i.amount ?? i.rate }}{{ i.method === 'PercentOfBasic' ? '%' : i.method === 'RateTimesUnits' ? ' per unit' : '' }}</td>
                <td class="whitespace-nowrap">{{ i.startDate }}</td><td class="whitespace-nowrap">{{ i.endDate }}</td>
                <td class="text-right whitespace-nowrap">
                  @if (canEdit) {
                    <button type="button" class="btn-light mr-2" (click)="edit(i)">Edit</button>
                    <button type="button" class="btn-light" (click)="remove(i)">Delete</button>
                  }
                </td>
              </tr>
            } @empty { <tr><td colspan="7" class="muted">No pay items yet. Start with BASIC.</td></tr> }
          </tbody>
        </table>
      </div>
      <p class="mt-3 text-xs muted">To change a salary and keep its history, end the old item and add a new one.</p>
    </div>
  `,
})
export class PayTabComponent implements OnInit {
  private dialog = inject(DialogService);
  private api = inject(Api);
  readonly employeeId = input.required<string>();
  readonly options = input.required<EmployeeOptions>();
  readonly canEdit = inject(AuthService).can('pay.manage');
  readonly words = words;
  readonly state = new PageState();
  readonly items = signal<RecurringItem[]>([]);
  readonly form = signal<Form | null>(null);

  ngOnInit(): void { void this.state.run(async () => this.items.set(await this.api.get<RecurringItem[]>(this.url()))); }

  method(f: Form): string { return this.options().transactionCodes.find(c => c.id === f.transactionCodeId)?.method ?? 'FixedAmount'; }

  edit(i: RecurringItem | null): void {
    const base = this.options().currencies.find(c => c.isBase)?.code ?? '';
    this.form.set({
      id: i?.id ?? null, transactionCodeId: i?.transactionCodeId ?? '', currency: i?.currency ?? base, amount: i?.amount ?? null, rate: i?.rate ?? null,
      startDate: i?.startDate ?? '', endDate: i?.endDate ?? '',
    });
  }

  async save(f: Form): Promise<void> {
    const body = { transactionCodeId: f.transactionCodeId, currency: f.currency, amount: f.amount, rate: f.rate, startDate: f.startDate, endDate: f.endDate || null };
    const ok = await this.state.run(async () => this.items.set(f.id
      ? await this.api.put<RecurringItem[]>(`${this.url()}/${f.id}`, body)
      : await this.api.post<RecurringItem[]>(this.url(), body)), 'Saved.');
    if (ok) this.form.set(null);
  }

  async remove(i: RecurringItem): Promise<void> {
    if (!await this.dialog.confirm(`Delete ${i.code} ${i.currency}?`)) return;
    await this.state.run(async () => {
      await this.api.delete(`${this.url()}/${i.id}`);
      this.items.set(this.items().filter(x => x.id !== i.id));
    }, 'Deleted.');
  }

  private url(): string { return `employees/${this.employeeId()}/items`; }
}
