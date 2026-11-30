import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { FREQUENCIES, PayGroup, PayPeriod } from '../../core/payroll.models';
import { DrawerComponent } from '../../shared/drawer.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';
import { Resource, ResourceListComponent } from '../../shared/resource-list.component';

const usesAnchor = (frequency: string) => frequency === 'Weekly' || frequency === 'Fortnightly';

@Component({
  selector: 'app-pay-groups',
  imports: [FormsModule, DrawerComponent, MessagesComponent, ResourceListComponent],
  template: `
    @if (config) { <app-resource-list [config]="config" /> }

    @if (selected(); as g) {
      <app-drawer [heading]="'Pay periods'" [subtitle]="g.name + ' · ' + g.frequency" (closed)="selected.set(null)">
        <app-messages [state]="state" />
        <div class="mb-4 flex flex-wrap items-end gap-3">
          <label class="w-32"><span class="label">Year</span><input class="input" type="number" name="year" [ngModel]="year" (ngModelChange)="changeYear($event)" min="2000" max="2100"></label>
          @if (canEdit() && !periods().length) { <button type="button" class="btn" [disabled]="state.busy()" (click)="generate(g)">Create periods</button> }
        </div>
        <ul class="space-y-2">
          @for (p of periods(); track p.id) {
            <li class="flex flex-wrap items-center gap-3 rounded-xl border border-slate-200 px-3 py-2 dark:border-slate-800">
              <span class="flex h-8 w-8 items-center justify-center rounded-lg bg-brand-100 text-xs font-semibold text-brand-700 dark:bg-brand-900/60 dark:text-brand-200">{{ p.number }}</span>
              <span class="min-w-0 flex-1 text-sm"><span class="block font-medium">{{ p.startDate }} to {{ p.endDate }}</span><span class="badge" [class.badge-on]="p.status === 'Open'" [class.badge-off]="p.status !== 'Open'">{{ p.status }}</span></span>
              <label class="text-xs muted">Pay date
                @if (canEdit() && p.status === 'Open') { <input class="input !w-40" type="date" [attr.aria-label]="'Pay date of period ' + p.number" [value]="p.payDate" (change)="setPayDate(p, $event)"> }
                @else { <span class="block text-sm font-medium">{{ p.payDate }}</span> }
              </label>
            </li>
          } @empty { <li class="py-8 text-center text-sm muted">No periods for this year.</li> }
        </ul>
      </app-drawer>
    }
  `,
})
export class PayGroupsComponent implements OnInit {
  private api = inject(Api);
  readonly canEdit = input(false);
  readonly state = new PageState();
  readonly periods = signal<PayPeriod[]>([]);
  readonly selected = signal<PayGroup | null>(null);
  year = new Date().getFullYear();
  config?: Resource<PayGroup>;

  ngOnInit(): void {
    const manage = this.canEdit();
    this.config = {
      singular: 'Pay group',
      load: () => this.api.get<PayGroup[]>('setup/pay-groups'),
      id: g => g.id,
      title: g => g.name,
      subtitle: g => g.code,
      active: g => g.isActive,
      tags: g => [g.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Inactive', tone: 'badge-off' }],
      columns: [{ label: 'Paid', value: g => g.frequency }, { label: 'Calendar starts', value: g => g.anchorDate ?? '' }, { label: 'Status', value: g => g.isActive ? 'Active' : 'Inactive' }],
      details: g => [['Code', g.code], ['Name', g.name], ['Paid', g.frequency], ...(g.anchorDate ? [['First day of a period', g.anchorDate] as [string, string]] : []), ['Status', g.isActive ? 'Active' : 'Inactive']],
      fields: [
        { key: 'code', label: 'Code', required: true, max: 20 },
        { key: 'name', label: 'Name', required: true, max: 200 },
        { key: 'frequency', label: 'Paid', type: 'select', options: () => FREQUENCIES.map(f => ({ value: f, label: f })) },
        { key: 'anchorDate', label: 'First day of any one pay period', type: 'date', required: true, show: m => usesAnchor(m['frequency']) },
        { key: 'isActive', label: 'Active', type: 'checkbox' },
      ],
      model: g => ({ code: g?.code ?? '', name: g?.name ?? '', frequency: g?.frequency ?? 'Monthly', anchorDate: g?.anchorDate ?? '', isActive: g?.isActive ?? true }),
      save: (m, g) => {
        const body = { ...m, anchorDate: usesAnchor(m['frequency']) ? m['anchorDate'] : null };
        return g ? this.api.put(`setup/pay-groups/${g.id}`, body) : this.api.post('setup/pay-groups', body);
      },
      remove: g => this.api.delete(`setup/pay-groups/${g.id}`),
      canCreate: manage,
      canEdit: () => manage,
      canDelete: () => manage,
      actions: [{ label: 'Pay periods', icon: 'calendar', run: g => this.open(g) }],
    };
  }

  async open(g: PayGroup): Promise<void> {
    this.selected.set(g);
    this.periods.set([]);
    await this.state.run(() => this.loadPeriods());
  }

  async changeYear(year: number): Promise<void> {
    this.year = year;
    this.periods.set([]);
    if (year >= 2000 && year <= 2100) await this.state.run(() => this.loadPeriods());
  }

  async generate(g: PayGroup): Promise<void> {
    await this.state.run(async () => this.periods.set(await this.api.post<PayPeriod[]>(`setup/pay-groups/${g.id}/periods/${this.year}`, {})), 'Periods created.');
  }

  async setPayDate(period: PayPeriod, event: Event): Promise<void> {
    const value = (event.target as HTMLInputElement).value;
    if (!value) return;
    await this.state.run(() => this.api.put(`setup/periods/${period.id}/pay-date`, value), 'Pay date saved.');
    await this.loadPeriods().catch(() => {});
  }

  private async loadPeriods(): Promise<void> {
    const group = this.selected()?.id;
    const year = this.year;
    const periods = await this.api.get<PayPeriod[]>(`setup/pay-groups/${group}/periods/${year}`);
    if (group === this.selected()?.id && year === this.year) this.periods.set(periods);
  }
}
