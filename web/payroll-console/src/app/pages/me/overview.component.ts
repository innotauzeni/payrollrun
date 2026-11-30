import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { MyOverview } from '../../core/self.models';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-my-overview',
  imports: [DecimalPipe, RouterLink, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header [heading]="'Hello, ' + (auth.user()?.name ?? '')" icon="home" subtitle="Your pay, leave and requests">
      <a class="btn-light" routerLink="/me/requests"><app-icon name="mail" [size]="16" />Make a request</a>
      <a class="btn" routerLink="/me/leave"><app-icon name="calendar" [size]="16" />Apply for leave</a>
    </app-page-header>
    <app-messages [state]="state" />
    @if (data(); as d) {
      @if (d.teamLeaveWaiting) { <a class="warn mb-4 block" routerLink="/me/leave">{{ d.teamLeaveWaiting }} leave request(s) from your team are waiting for you.</a> }
      <div class="mb-5 grid gap-4 lg:grid-cols-3">
        <article class="relative overflow-hidden rounded-2xl bg-linear-to-br from-brand-700 to-brand-950 p-6 text-white shadow-sm">
          @if (d.latestPayslip; as p) {
            <p class="text-sm text-brand-100">Latest net pay · {{ p.payDate }}</p>
            @for (t of p.totals; track t.currency) { <p class="mt-2 text-3xl font-semibold tabular-nums"><span class="text-lg text-brand-200">{{ t.currency }}</span> {{ t.netPay | number: '1.2-2' }}</p> }
            <a routerLink="/me/payslips" class="mt-3 inline-block text-sm text-brand-100 underline">View payslips</a>
          } @else { <p class="text-2xl font-semibold">No payslips yet</p><p class="mt-2 text-sm text-brand-100">They appear once payroll is released.</p> }
          <span class="absolute -top-6 -right-6 text-white/10"><app-icon name="money" [size]="140" /></span>
        </article>
        <section class="card lg:col-span-2">
          <h2 class="mb-1 font-semibold">{{ d.name }}</h2>
          <p class="text-sm muted">{{ d.employeeNumber }}{{ d.jobTitle ? ' · ' + d.jobTitle : '' }}{{ d.department ? ' · ' + d.department : '' }} · joined {{ d.hireDate }}</p>
          <div class="mt-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            @for (l of d.leave; track l.leaveTypeId) {
              <div class="panel rounded-xl p-3"><p class="text-sm muted">{{ l.leaveType }}</p><p class="text-2xl font-semibold tabular-nums">{{ l.balance }} <span class="text-sm font-normal muted">days</span></p>
                <p class="text-xs muted">Taken {{ l.taken }}{{ l.pending ? ' · waiting ' + l.pending : '' }}</p></div>
            } @empty { <p class="text-sm muted">No leave types are set up.</p> }
          </div>
        </section>
      </div>
      <div class="grid gap-5 lg:grid-cols-2">
        <section class="card">
          <h2 class="mb-3 font-semibold">My loans</h2>
          @for (l of d.loans; track l.id) {
            <div class="mb-3"><div class="mb-1 flex justify-between text-sm"><span>{{ l.name }}</span><span class="font-semibold">{{ l.currency }} {{ l.balance | number: '1.2-2' }} left</span></div>
              <div class="h-2 rounded-full bg-slate-100 dark:bg-slate-800"><div class="h-2 rounded-full bg-brand-600" [style.width.%]="(l.totalToRepay - l.balance) * 100 / l.totalToRepay"></div></div></div>
          } @empty { <p class="text-sm muted">No outstanding loans.</p> }
        </section>
        <a class="card flex items-center gap-4 transition hover:border-brand-500" routerLink="/me/requests">
          <span class="flex h-12 w-12 items-center justify-center rounded-xl bg-amber-100 text-amber-700 dark:bg-amber-900/50 dark:text-amber-200"><app-icon name="mail" [size]="22" /></span>
          <span><span class="block text-3xl font-semibold">{{ d.pendingRequests }}</span><span class="text-sm muted">requests waiting for a decision</span></span>
        </a>
      </div>
    }
  `,
})
export class MyOverviewComponent {
  private api = inject(Api);
  readonly auth = inject(AuthService);
  readonly state = new PageState();
  readonly data = signal<MyOverview | null>(null);

  constructor() { void this.state.run(async () => this.data.set(await this.api.get<MyOverview>('self'))); }
}
