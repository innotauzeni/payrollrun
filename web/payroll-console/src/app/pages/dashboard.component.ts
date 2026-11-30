import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Dashboard } from '../core/models';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageState } from '../shared/page';
import { statusBadge } from '../core/run.models';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

interface Tile { label: string; value: string | number; note: string; icon: string; link: string; tone: string }

@Component({
  selector: 'app-dashboard',
  imports: [DecimalPipe, RouterLink, IconComponent, MessagesComponent],
  template: `
    <section class="hero anim-rise relative mb-6 overflow-hidden rounded-3xl p-6 text-white shadow-xl sm:p-8">
      <span class="pointer-events-none absolute -right-8 -bottom-12 text-white/10"><app-icon name="money" [size]="220" /></span>
      <p class="text-sm font-medium text-white/70">{{ today }}</p>
      <h1 class="mt-1 !text-white text-3xl font-extrabold">{{ greeting }}</h1>
      <p class="mt-2 max-w-xl text-white/75">{{ auth.user()?.clientId ? 'Here is where your payroll stands.' : 'Here is where the platform stands.' }}</p>
      <div class="mt-5 flex flex-wrap gap-2">
        @for (q of quick(); track q.link) { <a class="inline-flex items-center gap-2 rounded-xl bg-white/15 px-4 py-2 text-sm font-semibold ring-1 ring-white/25 backdrop-blur transition hover:bg-white hover:text-brand-900" [routerLink]="q.link"><app-icon [name]="q.icon" [size]="16" />{{ q.label }}</a> }
        <button type="button" class="inline-flex cursor-pointer items-center gap-2 rounded-xl px-4 py-2 text-sm font-semibold text-white/80 transition hover:bg-white/10" (click)="load()">Refresh</button>
      </div>
    </section>
    <app-messages [state]="state" />

    @if (data(); as d) {
      @if (d.toDo?.length) {
        <div class="warn mb-5">
          <p class="mb-1 font-semibold">To finish setting up</p>
          <ul class="list-inside list-disc">@for (t of d.toDo; track t) { <li>{{ t }}</li> }</ul>
        </div>
      }

      <div class="mb-5 grid gap-4 lg:grid-cols-3">
        @if (d.payByMonth) {
          <article class="relative overflow-hidden rounded-3xl bg-linear-to-br from-brand-600 to-brand-900 p-6 text-white shadow-lg">
            <p class="text-sm text-brand-100">{{ latest() ? 'Net pay, ' + latest()!.label : 'Net pay' }}</p>
            @if (latest(); as l) {
              <p class="mt-2 text-4xl font-semibold tabular-nums"><span class="text-xl font-medium text-brand-200">{{ currency() }}</span> {{ l.netPay | number: '1.2-2' }}</p>
              <p class="mt-3 text-sm text-brand-100">{{ l.employees }} employees · employer contributions {{ l.employerCost | number: '1.2-2' }}</p>
            } @else {
              <p class="mt-3 text-2xl font-semibold">No approved payroll yet</p>
              <p class="mt-2 text-sm text-brand-100">Figures appear once a run is approved.</p>
            }
            <span class="absolute -top-6 -right-6 text-white/10"><app-icon name="money" [size]="150" /></span>
          </article>
        }
        <div class="grid grid-cols-2 gap-4" [class.lg:col-span-2]="d.payByMonth" [class.lg:col-span-3]="!d.payByMonth" [class.xl:grid-cols-4]="true">
          @for (k of tiles(); track k.label) {
            <a class="card anim-rise block !p-5 transition hover:-translate-y-1 hover:border-brand-400 hover:shadow-xl" [routerLink]="k.link">
              <span class="flex items-start justify-between gap-2">
                <span class="text-sm muted">{{ k.label }}</span>
                <span class="flex h-11 w-11 items-center justify-center rounded-2xl" [class]="k.tone"><app-icon [name]="k.icon" /></span>
              </span>
              <span class="mt-1 block text-4xl font-extrabold tracking-tight text-slate-900 tabular-nums dark:text-white">{{ k.value }}</span>
              <span class="mt-0.5 block text-xs muted">{{ k.note }}</span>
            </a>
          }
        </div>
      </div>

      @if (d.employees == null && !auth.user()?.clientId) {
        <div class="card text-sm muted">Choose a company at the top of the page to see its payroll.</div>
      }

      <div class="grid gap-5 xl:grid-cols-3">
        @if (d.payByMonth) {
          <section class="card xl:col-span-2">
            <div class="mb-4 flex flex-wrap items-center justify-between gap-2">
              <div><h2 class="font-semibold">Net pay by month</h2><p class="text-sm muted">Approved and closed runs, last 12 months</p></div>
              @if (currencies().length > 1) {
                <div class="flex gap-1">
                  @for (c of currencies(); track c) { <button type="button" [class.btn]="currency() === c" [class.btn-light]="currency() !== c" (click)="chosen.set(c)">{{ c }}</button> }
                </div>
              }
            </div>
            @if (bars().length) {
              <div class="flex h-64 items-end gap-2">
                @for (b of bars(); track b.label) {
                  <div class="flex h-full min-w-0 flex-1 flex-col items-center justify-end gap-1" [title]="b.label + ': ' + currency() + ' ' + (b.netPay | number: '1.2-2')">
                    <span class="text-[11px] tabular-nums muted">{{ b.netPay | number: '1.0-0' }}</span>
                    <span class="block w-full max-w-12 rounded-t-xl rounded-b-sm bg-linear-to-t from-brand-700 to-brand-400 transition hover:brightness-110" [style.height.%]="b.height"></span>
                    <span class="truncate text-xs muted">{{ b.short }}</span>
                  </div>
                }
              </div>
            } @else { <p class="flex h-64 items-center justify-center text-sm muted">No approved payroll yet.</p> }
          </section>
        }

        @if (d.byDepartment) {
          <section class="card">
            <h2 class="font-semibold">Staff by department</h2>
            <p class="mb-4 text-sm muted">Current employees</p>
            @for (x of d.byDepartment; track x.name) {
              <div class="mb-3">
                <div class="mb-1 flex justify-between text-sm"><span>{{ x.name }}</span><span class="font-semibold tabular-nums">{{ x.count }}</span></div>
                <div class="h-2 rounded-full bg-slate-100 dark:bg-slate-800"><div class="h-2 rounded-full bg-brand-600" [style.width.%]="x.count * 100 / departmentMax()"></div></div>
              </div>
            } @empty { <p class="py-8 text-center text-sm muted">No employees yet.</p> }
          </section>
        }

        @if (d.upcoming) {
          <section class="card xl:col-span-2">
            <h2 class="mb-3 font-semibold">Upcoming pay dates</h2>
            <div class="overflow-x-auto">
              <table class="table">
                <thead><tr><th>Pay group</th><th>Period</th><th>Pay date</th><th>Payroll</th></tr></thead>
                <tbody>
                  @for (p of d.upcoming; track $index) {
                    <tr><td>{{ p.payGroup }}</td><td>{{ p.year }} / {{ p.number }}</td><td>{{ p.payDate }}</td>
                      <td><span class="badge" [class.badge-on]="p.hasRun" [class.badge-off]="!p.hasRun">{{ p.hasRun ? 'Started' : 'Not started' }}</span></td></tr>
                  } @empty { <tr><td colspan="4" class="muted">No open periods. Create them under Company setup.</td></tr> }
                </tbody>
              </table>
            </div>
          </section>
          <section class="card">
            <h2 class="mb-3 font-semibold">Runs in progress</h2>
            @for (r of d.openRuns; track r.id) {
              <a class="menu-item mb-1 justify-between border border-slate-200 dark:border-slate-800" [routerLink]="['/runs', r.id]">
                <span><span class="block font-medium">{{ r.payGroup }}</span><span class="text-xs muted">{{ r.year }} / {{ r.number }}</span></span>
                <span class="badge" [class]="badge(r.status)">{{ r.status }}</span>
              </a>
            } @empty { <p class="py-8 text-center text-sm muted">Nothing waiting.</p> }
          </section>
        }
      </div>
    }
  `,
})
export class DashboardComponent {
  private api = inject(Api);
  readonly auth = inject(AuthService);
  readonly state = new PageState();
  readonly data = signal<Dashboard | null>(null);
  readonly chosen = signal('');
  readonly badge = statusBadge;
  readonly greeting = `${new Date().getHours() < 12 ? 'Good morning' : new Date().getHours() < 17 ? 'Good afternoon' : 'Good evening'}, ${this.auth.user()?.name ?? ''}`;
  readonly today = new Date().toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });

  readonly currencies = computed(() => [...new Set((this.data()?.payByMonth ?? []).map(p => p.currency))].sort((a, b) => a === 'USD' ? -1 : b === 'USD' ? 1 : a.localeCompare(b)));
  readonly currency = computed(() => this.currencies().includes(this.chosen()) ? this.chosen() : this.currencies()[0] ?? '');
  readonly bars = computed(() => {
    const rows = (this.data()?.payByMonth ?? []).filter(p => p.currency === this.currency());
    const max = Math.max(1, ...rows.map(r => r.netPay));
    return rows.map(r => ({ ...r, short: MONTHS[r.month - 1], label: `${MONTHS[r.month - 1]} ${r.year}`, height: Math.max(2, r.netPay * 85 / max) }));
  });
  readonly latest = computed(() => this.bars().at(-1) ?? null);
  readonly departmentMax = computed(() => Math.max(1, ...(this.data()?.byDepartment ?? []).map(d => d.count)));

  readonly tiles = computed<Tile[]>(() => {
    const d = this.data();
    if (!d) return [];
    const list: Tile[] = [];
    const teal = 'bg-brand-100 text-brand-700 dark:bg-brand-900/60 dark:text-brand-200';
    if (d.employees != null) {
      list.push({ label: 'Employees', value: d.employees, note: 'Currently employed', icon: 'group', link: '/employees', tone: teal });
      list.push({ label: 'Joining', value: d.newThisMonth ?? 0, note: 'This month', icon: 'plus', link: '/employees', tone: 'bg-emerald-100 text-emerald-700 dark:bg-emerald-900/60 dark:text-emerald-200' });
      list.push({ label: 'Leaving', value: d.leavingThisMonth ?? 0, note: 'This month', icon: 'logout', link: '/employees', tone: 'bg-amber-100 text-amber-700 dark:bg-amber-900/50 dark:text-amber-200' });
    }
    if (d.companies != null) list.push({ label: 'Companies', value: d.companies, note: 'On this platform', icon: 'building', link: '/companies', tone: teal });
    list.push({ label: 'Users', value: d.users, note: 'With access', icon: 'users', link: this.auth.can('users.manage') ? '/users' : '/dashboard', tone: 'bg-sky-100 text-sky-700 dark:bg-sky-900/50 dark:text-sky-200' });
    if (list.length < 4) list.push({ label: 'Branches', value: d.branches, note: 'Sites and offices', icon: 'building', link: this.auth.can('branches.view') ? '/branches' : '/dashboard', tone: teal });
    return list;
  });

  /** Shortcuts to what this user does most, limited to what they may open. */
  readonly quick = computed(() => [
    { label: 'Run payroll', icon: 'money', link: '/runs', permission: 'payroll.run' },
    { label: 'Employees', icon: 'group', link: '/employees', permission: 'employees.view' },
    { label: 'Timesheets', icon: 'history', link: '/timesheets', permission: 'attendance.view' },
    { label: 'Leave', icon: 'calendar', link: '/leave', permission: 'leave.view' },
    { label: 'Companies', icon: 'building', link: '/companies', permission: 'clients.manage' },
  ].filter(q => this.auth.can(q.permission) && (q.permission === 'clients.manage' || this.data()?.employees != null)).slice(0, 4));

  constructor() { void this.load(); }

  async load(): Promise<void> { await this.state.run(async () => this.data.set(await this.api.get<Dashboard>('dashboard'))); }
}
