import { Component, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { today } from '../core/leave.models';
import { RunListItem } from '../core/run.models';
import { KIND_NAME, StaffRequest, STATUS_TONE } from '../core/self.models';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState, utc } from '../shared/page';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

@Component({
  selector: 'app-requests',
  imports: [FormsModule, DrawerComponent, IconComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Employee requests" icon="check" subtitle="Review what staff have asked for" />
    <app-resource-list [config]="config" />

    @if (deciding(); as r) {
      <app-drawer [heading]="names[r.kind]" [subtitle]="r.employeeName + ' · ' + r.employeeNumber" (closed)="deciding.set(null)">
        @if (state.error()) { <p class="error mb-4" role="alert">{{ state.error() }}</p> }
        <dl class="mb-4 divide-y divide-slate-100 rounded-xl border border-slate-200 dark:divide-slate-800 dark:border-slate-800">
          @for (l of r.lines; track l[0]) { <div class="grid gap-1 px-4 py-2.5 sm:grid-cols-[11rem_1fr]"><dt class="text-sm muted">{{ l[0] }}</dt><dd class="text-sm font-medium break-words">{{ l[1] }}</dd></div> }
        </dl>
        <form class="grid gap-4 sm:grid-cols-2" (ngSubmit)="decide(r, true)">
          @if (r.kind === 'Loan') {
            <label><span class="label">Total to repay</span><input class="input" type="number" step="0.01" min="0" name="totalToRepay" [(ngModel)]="terms.totalToRepay"></label>
            <label><span class="label">Instalment each period</span><input class="input" type="number" step="0.01" min="0" name="instalment" [(ngModel)]="terms.instalment"></label>
            <label><span class="label">Start deducting from</span><input class="input" type="date" name="firstDeduction" [(ngModel)]="terms.firstDeduction"></label>
          }
          @if (r.kind === 'Overtime') {
            <label><span class="label">Pay in draft run</span><select class="input" name="runId" [(ngModel)]="terms.runId">@for (x of drafts(); track x.id) { <option [value]="x.id">{{ x.payGroup }} {{ x.year }} / {{ x.number }}</option> }</select></label>
            <label><span class="label">At the rate of</span><select class="input" name="recurringItemId" [(ngModel)]="terms.recurringItemId">@for (u of rates(); track u.id) { <option [value]="u.id">{{ u.name }}</option> }</select></label>
            @if (!rates().length) { <p class="warn sm:col-span-2">This employee has no earning priced per unit. Add an overtime rate on their Pay tab first.</p> }
          }
          @if (r.kind === 'BankAccount') { <p class="warn sm:col-span-2">Approving replaces the employee's {{ r.details.currency }} payment details. Confirm with them in person or by a known phone number first.</p> }
          <label class="sm:col-span-2"><span class="label">Reply to the employee (optional)</span><input class="input" name="note" maxlength="300" [(ngModel)]="terms.note"></label>
        </form>
        <button footer type="button" class="btn-light mr-auto !text-red-600" [disabled]="state.busy()" (click)="decide(r, false)">Reject</button>
        <button footer type="button" class="btn-light" (click)="deciding.set(null)">Close</button>
        <button footer type="button" class="btn" [disabled]="state.busy()" (click)="decide(r, true)"><app-icon name="check" [size]="16" />Approve</button>
      </app-drawer>
    }
  `,
})
export class RequestsComponent {
  private api = inject(Api);
  private list = viewChild.required(ResourceListComponent<StaffRequest>);
  readonly state = new PageState();
  readonly deciding = signal<StaffRequest | null>(null);
  readonly drafts = signal<RunListItem[]>([]);
  readonly rates = signal<{ id: string; name: string }[]>([]);
  readonly names = KIND_NAME;
  terms = this.blank();

  readonly config: Resource<StaffRequest> = {
    singular: 'Request',
    load: () => this.api.get<StaffRequest[]>('requests'),
    id: r => r.id,
    title: r => r.employeeName,
    subtitle: r => [r.number, r.summary].filter(Boolean).join(' · '),
    tags: r => [{ text: r.status, tone: STATUS_TONE[r.status] }],
    columns: [{ label: 'Kind', value: r => KIND_NAME[r.kind] }, { label: 'Sent', value: r => new Date(utc(r.createdAt)).toLocaleDateString() }, { label: 'State', value: r => r.status }],
    details: r => [['Employee', `${r.employeeName} (${r.employeeNumber})`], ...r.lines as [string, string][], ['State', r.status], ['Decided by', r.decidedBy ?? ''], ['Reply', r.decisionNote ?? '']],
    actions: [{ label: 'Decide', icon: 'check', show: r => r.status === 'Pending', run: r => this.open(r) }],
  };

  async open(r: StaffRequest): Promise<void> {
    this.terms = this.blank();
    this.terms.totalToRepay = r.details.amount ?? null;
    this.terms.instalment = r.details.amount && r.details.months ? Math.ceil(r.details.amount * 100 / r.details.months) / 100 : null;
    this.state.error.set('');
    this.rates.set([]);
    this.drafts.set([]);
    this.deciding.set(r);
    if (r.kind !== 'Overtime') return;
    await this.state.run(async () => {
      const year = new Date().getFullYear();
      const runs = (await Promise.all([year - 1, year, year + 1].map(y => this.api.get<RunListItem[]>('payroll-runs', { year: y })))).flat();
      this.drafts.set(runs.filter(x => x.status === 'Draft'));
      this.rates.set(await this.api.get<{ id: string; name: string }[]>(`requests/${r.id}/unit-items`));
      this.terms.runId = this.drafts()[0]?.id ?? '';
      this.terms.recurringItemId = this.rates()[0]?.id ?? '';
    });
  }

  async decide(r: StaffRequest, approve: boolean): Promise<void> {
    const t = this.terms;
    const body = {
      approve, note: t.note || null, totalToRepay: t.totalToRepay, instalment: t.instalment, firstDeduction: t.firstDeduction || null,
      runId: t.runId || null, recurringItemId: t.recurringItemId || null,
    };
    if (!await this.state.run(() => this.api.post(`requests/${r.id}/decide`, body))) return;
    this.deciding.set(null);
    await this.list().reload();
    this.list().state.message.set(approve ? 'Request approved.' : 'Request rejected.');
  }

  private blank() {
    return { note: '', totalToRepay: null as number | null, instalment: null as number | null, firstDeduction: today(), runId: '', recurringItemId: '' };
  }
}
