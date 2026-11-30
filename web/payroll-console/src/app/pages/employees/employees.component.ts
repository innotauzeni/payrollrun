import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { Paged } from '../../core/models';
import { Employee, EmployeeListItem, EmployeeOptions, PayGroup, words } from '../../core/payroll.models';
import { DialogService } from '../../shared/dialog.component';
import { DrawerComponent } from '../../shared/drawer.component';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { PageState } from '../../shared/page';
import { EndEmploymentComponent } from './end-employment.component';

interface Viewing { row: EmployeeListItem; details: [string, string][] }

@Component({
  selector: 'app-employees',
  imports: [EndEmploymentComponent, FormsModule, RouterLink, DrawerComponent, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Employees" icon="group" subtitle="People on the payroll">
      @if (auth.can('employees.import')) { <a routerLink="/import" class="btn-light"><app-icon name="upload" [size]="16" />Import from Excel</a> }
      @if (auth.can('employees.manage')) { <a routerLink="/employees/new" class="btn"><app-icon name="plus" [size]="16" />New employee</a> }
    </app-page-header>
    <app-messages [state]="state" />

    <div class="card !p-0">
      <form class="flex flex-wrap items-center gap-3 border-b border-slate-200 p-3 dark:border-slate-800" (ngSubmit)="load(1)">
        <label class="relative w-full sm:w-72">
          <span class="pointer-events-none absolute top-2.5 left-3 muted"><app-icon name="search" [size]="16" /></span>
          <input class="input !pl-9" name="search" [(ngModel)]="search" placeholder="Number or name" aria-label="Search employees">
        </label>
        <select class="input w-full sm:!w-52" name="payGroupId" [(ngModel)]="payGroupId" (ngModelChange)="load(1)" aria-label="Pay group">
          <option value="">All pay groups</option>
          @for (g of payGroups(); track g.id) { <option [value]="g.id">{{ g.name }}</option> }
        </select>
        <label class="flex items-center gap-2 text-sm"><input type="checkbox" class="switch" name="includeTerminated" [(ngModel)]="includeTerminated" (ngModelChange)="load(1)">Include former staff</label>
        <button class="btn-light" [disabled]="state.busy()">Search</button>
        <span class="ml-auto text-sm muted">{{ data()?.total ?? 0 }} employees</span>
      </form>

      <div class="hidden overflow-x-auto md:block">
        <table class="table">
          <thead><tr><th>Employee</th><th>Pay group</th><th>Department</th><th>Job title</th><th>Hired</th><th>Status</th><th class="text-right">Actions</th></tr></thead>
          <tbody>
            @for (e of data()?.items; track e.id) {
              <tr>
                <td><a class="flex items-center gap-3" [routerLink]="['/employees', e.id]">
                  <span class="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-brand-100 text-xs font-semibold text-brand-700 dark:bg-brand-900/60 dark:text-brand-200">{{ initials(e) }}</span>
                  <span><span class="block font-semibold hover:underline">{{ e.surname }}, {{ e.firstName }}</span><span class="block text-xs muted">{{ e.employeeNumber }}</span></span></a></td>
                <td>{{ e.payGroup }}</td><td>{{ e.department }}</td><td>{{ e.jobTitle }}</td><td class="whitespace-nowrap">{{ e.hireDate }}</td>
                <td><span class="badge" [class.badge-on]="!e.terminationDate" [class.badge-off]="e.terminationDate">{{ e.terminationDate ? 'Ends ' + e.terminationDate : 'Employed' }}</span></td>
                <td><div class="flex justify-end gap-1">
                  <button type="button" class="icon-btn" title="View details" [attr.aria-label]="'View ' + e.surname" (click)="view(e)"><app-icon name="eye" /></button>
                  @if (auth.can('employees.manage')) { <a class="icon-btn" title="Edit" [attr.aria-label]="'Edit ' + e.surname" [routerLink]="['/employees', e.id]"><app-icon name="edit" /></a> }
                  @if (canEnd && !e.terminationDate) { <button type="button" class="icon-btn" title="End employment" [attr.aria-label]="'End employment of ' + e.surname" (click)="ending.set(e)"><app-icon name="logout" /></button> }
                  @if (canDelete) { <button type="button" class="icon-btn hover:!bg-red-50 hover:!text-red-600 dark:hover:!bg-red-950" title="Delete" [attr.aria-label]="'Delete ' + e.surname" (click)="remove(e)"><app-icon name="trash" /></button> }
                </div></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <ul class="divide-y divide-slate-100 md:hidden dark:divide-slate-800">
        @for (e of data()?.items; track e.id) {
          <li class="p-4">
            <a class="flex items-center gap-3" [routerLink]="['/employees', e.id]">
              <span class="flex h-11 w-11 shrink-0 items-center justify-center rounded-full bg-brand-100 text-sm font-semibold text-brand-700 dark:bg-brand-900/60 dark:text-brand-200">{{ initials(e) }}</span>
              <span class="min-w-0 flex-1"><span class="block truncate font-semibold">{{ e.surname }}, {{ e.firstName }}</span><span class="block truncate text-xs muted">{{ e.employeeNumber }} · {{ e.payGroup }}{{ e.department ? ' · ' + e.department : '' }}</span></span>
              <span class="badge" [class.badge-on]="!e.terminationDate" [class.badge-off]="e.terminationDate">{{ e.terminationDate ? 'Leaving' : 'Employed' }}</span>
            </a>
            <div class="mt-2 flex justify-end gap-1">
              <button type="button" class="icon-btn" [attr.aria-label]="'View ' + e.surname" (click)="view(e)"><app-icon name="eye" /></button>
              @if (auth.can('employees.manage')) { <a class="icon-btn" [attr.aria-label]="'Edit ' + e.surname" [routerLink]="['/employees', e.id]"><app-icon name="edit" /></a> }
              @if (canEnd && !e.terminationDate) { <button type="button" class="icon-btn" [attr.aria-label]="'End employment of ' + e.surname" (click)="ending.set(e)"><app-icon name="logout" /></button> }
              @if (canDelete) { <button type="button" class="icon-btn" [attr.aria-label]="'Delete ' + e.surname" (click)="remove(e)"><app-icon name="trash" /></button> }
            </div>
          </li>
        }
      </ul>

      @if (data() && !data()!.items.length) { <p class="py-14 text-center text-sm muted">No employees found.</p> }
      @if (data(); as d) {
        @if (d.total > d.pageSize) {
          <div class="flex items-center justify-between border-t border-slate-200 p-3 text-sm muted dark:border-slate-800">
            <span>Page {{ d.page }}</span>
            <div class="flex gap-2">
              <button type="button" class="btn-light" [disabled]="d.page <= 1" (click)="load(d.page - 1)">Previous</button>
              <button type="button" class="btn-light" [disabled]="d.page * d.pageSize >= d.total" (click)="load(d.page + 1)">Next</button>
            </div>
          </div>
        }
      }
    </div>

    @if (ending(); as e) {
      <app-end-employment [employeeId]="e.id" [payGroupId]="e.payGroupId" [name]="e.firstName + ' ' + e.surname + ' · ' + e.employeeNumber" (closed)="ending.set(null)" (saved)="ended()" />
    }

    @if (viewing(); as v) {
      <app-drawer [heading]="v.row.firstName + ' ' + v.row.surname" [subtitle]="v.row.employeeNumber" (closed)="viewing.set(null)">
        <dl class="divide-y divide-slate-100 rounded-xl border border-slate-200 dark:divide-slate-800 dark:border-slate-800">
          @for (d of v.details; track d[0]) { <div class="grid gap-1 px-4 py-3 sm:grid-cols-[11rem_1fr]"><dt class="text-sm muted">{{ d[0] }}</dt><dd class="text-sm font-medium break-words">{{ d[1] || '—' }}</dd></div> }
        </dl>
        @if (canDelete) { <button footer type="button" class="btn-light mr-auto !text-red-600" (click)="remove(v.row)"><app-icon name="trash" [size]="16" />Delete</button> }
        <button footer type="button" class="btn-light" (click)="viewing.set(null)">Close</button>
        <a footer class="btn" [routerLink]="['/employees', v.row.id]">Open full record</a>
      </app-drawer>
    }
  `,
})
export class EmployeesComponent {
  private api = inject(Api);
  private dialog = inject(DialogService);
  readonly auth = inject(AuthService);
  readonly canDelete = this.auth.can('employees.manage') && this.auth.can('pay.manage');
  readonly canEnd = this.auth.can('employees.manage') && this.auth.can('pay.manage');
  readonly ending = signal<EmployeeListItem | null>(null);
  readonly state = new PageState();
  readonly data = signal<Paged<EmployeeListItem> | null>(null);
  readonly payGroups = signal<PayGroup[]>([]);
  readonly viewing = signal<Viewing | null>(null);
  private options?: EmployeeOptions;
  search = '';
  payGroupId = '';
  includeTerminated = false;

  constructor() {
    void this.state.run(async () => {
      this.options = await this.api.get<EmployeeOptions>('employees/options');
      this.payGroups.set(this.options.payGroups);
      await this.fetch(1);
    });
  }

  initials(e: EmployeeListItem): string { return `${e.firstName[0] ?? ''}${e.surname[0] ?? ''}`.toUpperCase(); }

  async load(page: number): Promise<void> { await this.state.run(() => this.fetch(page)); }

  async ended(): Promise<void> {
    this.ending.set(null);
    await this.state.run(() => this.fetch(1), 'Employment ended. Calculate any draft run again.');
  }

  async view(row: EmployeeListItem): Promise<void> {
    await this.state.run(async () => {
      const { data: d } = await this.api.get<Employee>(`employees/${row.id}`);
      const name = (list: { id: string; name: string }[] | undefined, id: string | null) => list?.find(x => x.id === id)?.name ?? '';
      this.viewing.set({ row, details: [
        ['Pay group', row.payGroup], ['Employment type', words(d.employmentType)], ['Hire date', d.hireDate], ['Employment ended', d.terminationDate ?? ''],
        ['Department', row.department ?? ''], ['Job title', row.jobTitle ?? ''], ['Branch', name(this.options?.branches, d.branchId)], ['Grade', name(this.options?.grades, d.gradeId)],
        ['National ID', d.nationalId ?? ''], ['Gender', d.gender === 'Unspecified' ? '' : d.gender], ['Date of birth', d.dateOfBirth ?? ''],
        ['Email', d.email ?? ''], ['Phone', d.phone ?? ''], ['Address', d.address ?? ''], ['Tax number', d.taxNumber ?? ''], ['NSSA number', d.nssaNumber ?? ''],
      ] });
    });
  }

  async remove(e: EmployeeListItem): Promise<void> {
    if (!await this.dialog.confirm(`Delete ${e.firstName} ${e.surname} (${e.employeeNumber}) and their pay details? This cannot be undone.`, 'Delete')) return;
    this.viewing.set(null);
    await this.state.run(async () => { await this.api.delete(`employees/${e.id}`); await this.fetch(1); }, 'Employee deleted.');
  }

  private async fetch(page: number): Promise<void> {
    this.data.set(await this.api.get<Paged<EmployeeListItem>>('employees',
      { search: this.search, payGroupId: this.payGroupId, includeTerminated: String(this.includeTerminated), page }));
  }
}
