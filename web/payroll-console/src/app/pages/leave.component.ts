import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Picker, pickerOptions, today } from '../core/leave.models';
import { DialogService } from '../shared/dialog.component';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';
import { Resource, ResourceListComponent, Tag } from '../shared/resource-list.component';

interface LeaveType { id: string; code: string; name: string; daysPerYear: number; isPaid: boolean; allowNegative: boolean; accrueFrom?: string; isActive: boolean }
interface Holiday { id: string; date: string; name: string }
interface Leave {
  number?: string;
  id: string; employeeId: string; employeeNumber: string; employeeName: string; leaveTypeId: string; leaveType: string; isPaid: boolean;
  startDate: string; endDate: string; days: number; status: string; note?: string; recordedBy?: string; decidedBy?: string;
}
interface Balance { employeeId: string; employeeNumber: string; employeeName: string; leaveTypeId: string; leaveType: string; earned: number; adjusted: number; taken: number; pending: number; balance: number }

const TABS = ['Requests', 'Balances', 'Leave types', 'Public holidays'] as const;
const tone: Record<string, Tag['tone']> = { Pending: 'badge-warn', Approved: 'badge-on', Rejected: 'badge-bad', Cancelled: 'badge-off' };

@Component({
  selector: 'app-leave',
  imports: [FormsModule, DrawerComponent, IconComponent, MessagesComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Leave" icon="calendar" subtitle="Requests, balances and the working calendar">
      @if (tab() === 'Balances' && manage) { <button type="button" class="btn" (click)="startAdjust()"><app-icon name="plus" [size]="16" />Opening balance or correction</button> }
    </app-page-header>
    <div class="mb-4 flex gap-2 overflow-x-auto pb-1" role="group" aria-label="Leave">
      @for (t of tabs; track t) { <button type="button" class="shrink-0" [class.btn]="tab() === t" [class.btn-light]="tab() !== t" [attr.aria-pressed]="tab() === t" (click)="open(t)">{{ t }}</button> }
    </div>

    @switch (tab()) {
      @case ('Requests') { <app-resource-list [config]="requests" /> }
      @case ('Leave types') { <app-resource-list [config]="types" /> }
      @case ('Public holidays') { <app-resource-list [config]="holidays" /> }
      @case ('Balances') {
        <app-messages [state]="state" />
        <div class="card !p-0">
          <div class="flex flex-wrap items-end gap-3 border-b border-slate-200 p-3 dark:border-slate-800">
            <label class="w-44"><span class="label">As at</span><input class="input" type="date" name="asAt" [(ngModel)]="asAt" (change)="loadBalances()"></label>
            <label class="grow sm:max-w-xs"><span class="label">Search</span><input class="input" name="balanceSearch" placeholder="Employee or leave type" [ngModel]="search()" (ngModelChange)="search.set($event)"></label>
          </div>
          <div class="overflow-x-auto">
            <table class="table">
              <thead><tr><th>Employee</th><th>Leave</th><th class="num">Earned</th><th class="num">Adjusted</th><th class="num">Taken</th><th class="num">Pending</th><th class="num">Balance</th></tr></thead>
              <tbody>
                @for (b of shown(); track b.employeeId + b.leaveTypeId) {
                  <tr><td><span class="font-medium">{{ b.employeeName }}</span><span class="block text-xs muted">{{ b.employeeNumber }}</span></td><td>{{ b.leaveType }}</td>
                    <td class="num">{{ b.earned }}</td><td class="num">{{ b.adjusted }}</td><td class="num">{{ b.taken }}</td><td class="num">{{ b.pending }}</td>
                    <td class="num font-semibold" [class.text-red-600]="b.balance < 0">{{ b.balance }}</td></tr>
                } @empty { <tr><td colspan="7" class="!py-12 text-center muted">Add leave types and employees to see balances.</td></tr> }
              </tbody>
            </table>
          </div>
        </div>
      }
    }

    @if (adjusting()) {
      <app-drawer heading="Opening balance or correction" subtitle="Add days, or enter a minus figure to take days away" (closed)="adjusting.set(false)">
        @if (adjustState.error()) { <p class="error mb-4" role="alert">{{ adjustState.error() }}</p> }
        <form id="adjust-form" class="grid gap-4 sm:grid-cols-2" (ngSubmit)="saveAdjust()">
          <label class="sm:col-span-2"><span class="label">Employee</span><select class="input" name="employeeId" [(ngModel)]="adjust.employeeId">@for (o of employeeOptions(); track o.value) { <option [value]="o.value">{{ o.label }}</option> }</select></label>
          <label><span class="label">Leave type</span><select class="input" name="leaveTypeId" [(ngModel)]="adjust.leaveTypeId">@for (t of typeList(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }</select></label>
          <label><span class="label">Days</span><input class="input" type="number" step="0.5" name="days" [(ngModel)]="adjust.days"></label>
          <label><span class="label">Date</span><input class="input" type="date" name="date" [(ngModel)]="adjust.date"></label>
          <label><span class="label">Reason</span><input class="input" name="reason" maxlength="200" [(ngModel)]="adjust.reason"></label>
          <p class="text-xs muted sm:col-span-2">If you enter an opening balance, set "Earn from" on the leave type to the same date so days are not counted twice.</p>
        </form>
        <button footer type="button" class="btn-light" (click)="adjusting.set(false)">Cancel</button>
        <button footer type="submit" form="adjust-form" class="btn" [disabled]="adjustState.busy() || !adjust.employeeId || !adjust.leaveTypeId || !adjust.days || !adjust.reason">Save</button>
      </app-drawer>
    }
  `,
})
export class LeaveComponent {
  private api = inject(Api);
  private dialog = inject(DialogService);
  readonly manage = inject(AuthService).can('leave.manage');
  private list = viewChild(ResourceListComponent);
  private employees: Picker[] = [];
  readonly typeList = signal<LeaveType[]>([]);
  readonly employeeOptions = signal<{ value: string; label: string }[]>([]);
  readonly tabs = TABS;
  readonly tab = signal<(typeof TABS)[number]>('Requests');
  readonly state = new PageState();
  readonly adjustState = new PageState();
  readonly balances = signal<Balance[]>([]);
  readonly search = signal('');
  readonly adjusting = signal(false);
  readonly shown = computed(() => {
    const q = this.search().trim().toLowerCase();
    return this.balances().filter(b => !q || `${b.employeeName} ${b.employeeNumber} ${b.leaveType}`.toLowerCase().includes(q));
  });
  asAt = today();
  adjust = { employeeId: '', leaveTypeId: '', date: today(), days: null as number | null, reason: '' };

  readonly requests: Resource<Leave> = {
    singular: 'Leave request',
    load: async () => {
      await this.loadChoices();
      return this.api.get<Leave[]>('leave');
    },
    id: l => l.id,
    title: l => l.employeeName,
    subtitle: l => `${l.number ? l.number + ' · ' : ''}${l.leaveType}${l.isPaid ? '' : ' (unpaid)'}`,
    tags: l => [{ text: l.status, tone: tone[l.status] }],
    columns: [{ label: 'From', value: l => l.startDate }, { label: 'To', value: l => l.endDate }, { label: 'Days', value: l => String(l.days) }, { label: 'State', value: l => l.status }],
    details: l => [['Employee', `${l.employeeName} (${l.employeeNumber})`], ['Leave', l.leaveType], ['Paid', l.isPaid ? 'Yes' : 'No'], ['First day', l.startDate], ['Last day', l.endDate],
      ['Working days', String(l.days)], ['State', l.status], ['Note', l.note ?? ''], ['Recorded by', l.recordedBy ?? ''], ['Decided by', l.decidedBy ?? '']],
    fields: [
      { key: 'employeeId', label: 'Employee', type: 'select', required: true, wide: true, options: () => pickerOptions(this.employees) },
      { key: 'leaveTypeId', label: 'Leave type', type: 'select', required: true, wide: true, options: () => this.typeList().filter(t => t.isActive).map(t => ({ value: t.id, label: t.name })) },
      { key: 'startDate', label: 'First day', type: 'date', required: true },
      { key: 'endDate', label: 'Last day', type: 'date', required: true, hint: 'Weekends and public holidays are not counted.' },
      { key: 'note', label: 'Note', type: 'textarea', wide: true, max: 300 },
    ],
    model: l => ({ employeeId: l?.employeeId ?? '', leaveTypeId: l?.leaveTypeId ?? '', startDate: l?.startDate ?? today(), endDate: l?.endDate ?? today(), note: l?.note ?? '' }),
    save: (m, l) => l ? this.api.put(`leave/${l.id}`, m) : this.api.post('leave', m),
    remove: l => this.api.delete(`leave/${l.id}`),
    canCreate: this.manage,
    canEdit: l => this.manage && l.status === 'Pending',
    canDelete: l => this.manage && l.status !== 'Approved',
    actions: [
      { label: 'Approve', icon: 'check', show: l => this.manage && l.status === 'Pending', run: l => this.decide(l, 'Approved') },
      { label: 'Reject', icon: 'close', show: l => this.manage && l.status === 'Pending', run: l => this.decide(l, 'Rejected') },
      { label: 'Cancel leave', icon: 'power', show: l => this.manage && l.status === 'Approved', run: l => this.decide(l, 'Cancelled') },
    ],
  };

  readonly types: Resource<LeaveType> = {
    singular: 'Leave type',
    load: () => this.api.get<LeaveType[]>('leave/types'),
    id: t => t.id,
    title: t => t.name,
    subtitle: t => t.code,
    active: t => t.isActive,
    tags: t => [t.isPaid ? { text: 'Paid', tone: 'badge-on' } : { text: 'Unpaid', tone: 'badge-warn' }, ...(t.isActive ? [] : [{ text: 'Inactive', tone: 'badge-off' as const }])],
    columns: [{ label: 'Days a year', value: t => String(t.daysPerYear) }, { label: 'Pay', value: t => t.isPaid ? 'Paid' : 'Unpaid' }, { label: 'Earn from', value: t => t.accrueFrom ?? 'Hire date' }],
    details: t => [['Code', t.code], ['Name', t.name], ['Days a year', String(t.daysPerYear)], ['Paid', t.isPaid ? 'Yes' : 'No'], ['May go below zero', t.allowNegative ? 'Yes' : 'No'], ['Earn from', t.accrueFrom ?? 'Hire date']],
    fields: [
      { key: 'code', label: 'Code', required: true, max: 20 },
      { key: 'name', label: 'Name', required: true, max: 200 },
      { key: 'daysPerYear', label: 'Days earned a year', type: 'number', required: true, hint: 'A twelfth for each completed month. Check your contract and labour law.' },
      { key: 'accrueFrom', label: 'Earn from (optional)', type: 'date' },
      { key: 'isPaid', label: 'Paid leave', type: 'checkbox', hint: 'Unpaid leave reduces basic pay.' },
      { key: 'allowNegative', label: 'May go below zero', type: 'checkbox' },
      { key: 'isActive', label: 'Active', type: 'checkbox' },
    ],
    model: t => ({ code: t?.code ?? '', name: t?.name ?? '', daysPerYear: t?.daysPerYear ?? 0, accrueFrom: t?.accrueFrom ?? '', isPaid: t?.isPaid ?? true, allowNegative: t?.allowNegative ?? false, isActive: t?.isActive ?? true }),
    save: (m, t) => {
      const body = { ...m, daysPerYear: m['daysPerYear'] || 0, accrueFrom: m['accrueFrom'] || null };
      return t ? this.api.put(`leave/types/${t.id}`, body) : this.api.post('leave/types', body);
    },
    remove: t => this.api.delete(`leave/types/${t.id}`),
    canCreate: this.manage,
    canEdit: () => this.manage,
    canDelete: () => this.manage,
  };

  readonly holidays: Resource<Holiday> = {
    singular: 'Holiday',
    load: () => this.api.get<Holiday[]>('leave/holidays'),
    id: h => h.id,
    title: h => h.name,
    subtitle: h => h.date,
    columns: [{ label: 'Date', value: h => h.date }, { label: 'Day', value: h => new Date(h.date + 'T00:00:00').toLocaleDateString(undefined, { weekday: 'long' }) }],
    details: h => [['Name', h.name], ['Date', h.date]],
    fields: [{ key: 'date', label: 'Date', type: 'date', required: true }, { key: 'name', label: 'Name', required: true, max: 100 }],
    model: h => ({ date: h?.date ?? today(), name: h?.name ?? '' }),
    save: (m, h) => h ? this.api.put(`leave/holidays/${h.id}`, m) : this.api.post('leave/holidays', m),
    remove: h => this.api.delete(`leave/holidays/${h.id}`),
    canCreate: this.manage,
    canEdit: () => this.manage,
    canDelete: () => this.manage,
  };

  async open(tab: (typeof TABS)[number]): Promise<void> {
    this.tab.set(tab);
    if (tab === 'Balances') await this.loadBalances();
  }

  async loadBalances(): Promise<void> {
    if (!this.asAt) return;
    await this.state.run(async () => {
      await this.loadChoices();
      this.balances.set(await this.api.get<Balance[]>('leave/balances', { asAt: this.asAt }));
    });
  }

  startAdjust(): void {
    this.adjust = { employeeId: '', leaveTypeId: this.typeList()[0]?.id ?? '', date: today(), days: null, reason: '' };
    this.adjustState.error.set('');
    this.adjusting.set(true);
  }

  async saveAdjust(): Promise<void> {
    if (!await this.adjustState.run(() => this.api.post('leave/adjustments', this.adjust))) return;
    this.adjusting.set(false);
    await this.loadBalances();
  }

  private async decide(leave: Leave, status: string): Promise<void> {
    const verb = status === 'Approved' ? 'Approve' : status === 'Rejected' ? 'Reject' : 'Cancel';
    if (!await this.dialog.confirm(`${verb} ${leave.days} days of ${leave.leaveType} for ${leave.employeeName}?`, verb)) return;
    const list = this.list() as ResourceListComponent<Leave> | undefined;
    if (!list) return;
    if (await list.state.run(() => this.api.post(`leave/${leave.id}/status/${status}`, {}))) {
      await list.reload();
      list.state.message.set(`Leave ${status.toLowerCase()}.`);
    }
  }

  private async loadChoices(): Promise<void> {
    this.employees = await this.api.get<Picker[]>('leave/employees');
    this.employeeOptions.set(pickerOptions(this.employees));
    this.typeList.set(await this.api.get<LeaveType[]>('leave/types'));
  }
}
