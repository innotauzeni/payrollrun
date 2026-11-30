import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { EmployeeOptions, PayGroup, PayPeriod } from '../../core/payroll.models';
import { Run, RunListItem, statusBadge } from '../../core/run.models';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-runs',
  imports: [DecimalPipe, FormsModule, RouterLink, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Payroll runs" subtitle="Prepare, approve and pay each period" icon="money">
      <label class="flex items-center gap-2 text-sm">Year <input class="input !w-28" type="number" name="year" [ngModel]="year" (ngModelChange)="changeYear($event)" min="2000" max="2100"></label>
      @if (canRun) { <button type="button" class="btn" (click)="start()"><app-icon name="plus" [size]="16" />New run</button> }
    </app-page-header>
    <app-messages [state]="state" />

    @if (creating()) {
      <form class="card mb-5 flex flex-wrap items-end gap-3" (ngSubmit)="create()">
        <label class="min-w-52"><span class="label">Pay group</span>
          <select class="input" name="payGroupId" [ngModel]="payGroupId" (ngModelChange)="chooseGroup($event)">
            @for (g of groups(); track g.id) { <option [value]="g.id">{{ g.name }}</option> }
          </select>
        </label>
        <label class="min-w-64"><span class="label">Open period of {{ year }}</span>
          <select class="input" name="periodId" [(ngModel)]="periodId">
            @for (p of periods(); track p.id) { <option [value]="p.id">{{ p.number }}: {{ p.startDate }} to {{ p.endDate }}</option> }
          </select>
        </label>
        <button class="btn" [disabled]="state.busy() || !periodId">Create run</button>
        <button type="button" class="btn-light" (click)="creating.set(false)">Cancel</button>
        @if (!groups().length) { <p class="w-full text-sm muted">Add a pay group and its periods under Company setup first.</p> }
      </form>
    }

    <div class="card overflow-x-auto !p-0">
      <table class="table">
        <thead><tr><th>Period</th><th>Pay group</th><th>Pay date</th><th class="num">Employees</th><th class="num">Net pay</th><th>Status</th></tr></thead>
        <tbody>
          @for (r of runs(); track r.id) {
            <tr>
              <td><a class="link font-semibold hover:underline" [routerLink]="['/runs', r.id]">{{ r.year }} / {{ r.number }}</a><span class="block text-xs muted">{{ r.reference ? r.reference + ' · ' : '' }}{{ r.startDate }} to {{ r.endDate }}</span></td>
              <td>{{ r.payGroup }}</td><td class="whitespace-nowrap">{{ r.payDate }}</td>
              <td class="num">{{ r.employees }} @if (r.errors) { <span class="badge badge-bad ml-1">{{ r.errors }} errors</span> }</td>
              <td class="num">@for (t of r.totals; track t.currency) { <span class="block">{{ t.currency }} {{ t.netPay | number: '1.2-2' }}</span> }</td>
              <td><span class="badge" [class]="badge(r.status)">{{ r.status }}</span></td>
            </tr>
          } @empty { <tr><td colspan="6" class="!py-10 text-center muted">No payroll runs in {{ year }}.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class RunsComponent {
  private api = inject(Api);
  private router = inject(Router);
  readonly canRun = inject(AuthService).can('payroll.run');
  readonly state = new PageState();
  readonly runs = signal<RunListItem[]>([]);
  readonly groups = signal<PayGroup[]>([]);
  readonly periods = signal<PayPeriod[]>([]);
  readonly creating = signal(false);
  readonly badge = statusBadge;
  year = new Date().getFullYear();
  payGroupId = '';
  periodId = '';

  constructor() { void this.state.run(() => this.load()); }

  async changeYear(year: number): Promise<void> {
    this.year = year;
    this.runs.set([]);
    this.creating.set(false);
    if (year >= 2000 && year <= 2100) await this.state.run(() => this.load());
  }

  async start(): Promise<void> {
    this.creating.set(true);
    await this.state.run(async () => {
      this.groups.set((await this.api.get<EmployeeOptions>('employees/options')).payGroups.filter(g => g.isActive));
      await this.chooseGroup(this.payGroupId || (this.groups()[0]?.id ?? ''));
    });
  }

  async chooseGroup(id: string): Promise<void> {
    this.payGroupId = id;
    this.periodId = '';
    this.periods.set([]);
    if (!id) return;
    const periods = await this.api.get<PayPeriod[]>(`setup/pay-groups/${id}/periods/${this.year}`);
    if (id !== this.payGroupId) return;
    const taken = new Set(this.runs().map(r => `${r.startDate}|${r.endDate}|${r.payGroup}`));
    const name = this.groups().find(g => g.id === id)?.name;
    const free = periods.filter(p => p.status === 'Open' && !taken.has(`${p.startDate}|${p.endDate}|${name}`));
    this.periods.set(free);
    const today = new Date().toISOString().slice(0, 10);
    this.periodId = (free.find(p => p.startDate <= today && p.endDate >= today) ?? free[0])?.id ?? '';
  }

  async create(): Promise<void> {
    let id = '';
    if (await this.state.run(async () => id = (await this.api.post<Run>('payroll-runs', this.periodId)).run.id)) await this.router.navigate(['/runs', id]);
  }

  private async load(): Promise<void> {
    const year = this.year;
    const runs = await this.api.get<RunListItem[]>('payroll-runs', { year });
    if (year === this.year) this.runs.set(runs);
  }
}
