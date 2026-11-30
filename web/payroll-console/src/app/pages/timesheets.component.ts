import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { RunListItem } from '../core/run.models';
import { clock, ClockImport, daysFromNow, Punch, SendResult, TimesheetDay, weekday } from '../core/time.models';
import { DialogService } from '../shared/dialog.component';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';
import { Resource, ResourceListComponent, Tag } from '../shared/resource-list.component';

const TONE: Record<string, Tag['tone']> = { Worked: 'badge-on', Absent: 'badge-bad', Incomplete: 'badge-warn', RestDay: 'badge-off', Holiday: 'badge-info', Leave: 'badge-info' };
const NAME: Record<string, string> = { Worked: 'Worked', Absent: 'Absent', Incomplete: 'Clocking missing', RestDay: 'Rest day', Holiday: 'Holiday', Leave: 'On leave' };
const FILTERS = ['All days', 'Needs attention', 'Extra hours'] as const;
const hours = (v: number) => v ? String(v) : '';

@Component({
  selector: 'app-timesheets',
  imports: [FormsModule, DrawerComponent, IconComponent, MessagesComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Timesheets" icon="history" subtitle="Clockings become hours; approved hours go to payroll">
      @if (manage) { <button type="button" class="btn-light" (click)="startImport()"><app-icon name="upload" [size]="16" />Import clockings</button> }
      @if (send) { <button type="button" class="btn" (click)="startSend()"><app-icon name="money" [size]="16" />Send to payroll</button> }
    </app-page-header>
    <app-messages [state]="state" />

    <section class="card mb-4 flex flex-wrap items-end gap-3">
      <label class="w-40"><span class="label">From</span><input class="input" type="date" name="from" [(ngModel)]="from" (change)="reload()"></label>
      <label class="w-40"><span class="label">To</span><input class="input" type="date" name="to" [(ngModel)]="to" (change)="reload()"></label>
      <label class="w-44"><span class="label">Show</span><select class="input" name="show" [(ngModel)]="show" (change)="reload()">@for (f of filters; track f) { <option [value]="f">{{ f }}</option> }</select></label>
      @if (manage) {
        <div class="ml-auto flex flex-wrap gap-2">
          <button type="button" class="btn-light" [disabled]="state.busy()" (click)="calculate()">Work out hours</button>
          <button type="button" class="btn" [disabled]="state.busy()" (click)="approveAll()"><app-icon name="check" [size]="16" />Approve all</button>
        </div>
      }
    </section>

    <div class="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
      @for (t of totals(); track t.label) { <div class="card !p-4"><p class="text-sm muted">{{ t.label }}</p><p class="text-2xl font-semibold tabular-nums">{{ t.value }}</p></div> }
    </div>

    <app-resource-list [config]="config" />

    @if (punching(); as day) {
      <app-drawer heading="Clockings" [subtitle]="day.employeeName + ' · ' + weekday(day.date) + ' ' + day.date" (closed)="closePunches()">
        @if (panel.error()) { <p class="error mb-4" role="alert">{{ panel.error() }}</p> }
        <ul class="mb-4 divide-y divide-slate-100 rounded-xl border border-slate-200 dark:divide-slate-800 dark:border-slate-800">
          @for (p of punches(); track p.id) {
            <li class="flex items-center gap-3 px-4 py-2"><span class="font-semibold tabular-nums">{{ clock(p.at, day.date) }}</span><span class="flex-1 text-xs muted">{{ p.enteredBy ? 'Typed by ' + p.enteredBy : 'From the machine' }}</span>
              @if (manage) { <button type="button" class="icon-btn" [attr.aria-label]="'Remove ' + clock(p.at, day.date)" (click)="removePunch(day, p)"><app-icon name="trash" /></button> }</li>
          } @empty { <li class="px-4 py-3 text-sm muted">No clockings for this day.</li> }
        </ul>
        @if (manage) {
          <form class="flex flex-wrap items-end gap-3" (ngSubmit)="addPunch(day)">
            <label class="grow"><span class="label">Add a clocking</span><input class="input" type="datetime-local" name="punchAt" [(ngModel)]="punchAt"></label>
            <button class="btn" [disabled]="panel.busy() || !punchAt"><app-icon name="plus" [size]="16" />Add</button>
          </form>
          <p class="mt-3 text-xs muted">The day is worked out again when you close this panel, unless it is approved or its hours were typed.</p>
        }
        <button footer type="button" class="btn-light" (click)="closePunches()">Close</button>
      </app-drawer>
    }

    @if (importing()) {
      <app-drawer heading="Import clockings" subtitle="From your clocking machine: Excel, CSV or text" (closed)="importing.set(false)">
        @if (panel.error()) { <p class="error mb-4" role="alert">{{ panel.error() }}</p> }
        <p class="mb-3 text-sm muted">The file needs the employee or clock number and the date and time of each clocking. Dates with slashes are read day first.</p>
        <input type="file" accept=".csv,.txt,.dat,.xlsx" class="mb-4 w-full text-sm" aria-label="Clocking file" (change)="pick($event)">
        @if (result(); as r) {
          @if (r.errors.length) {
            <p class="error mb-2">Nothing was imported. Fix these and check again.</p>
            <table class="table"><thead><tr><th>Row</th><th>Column</th><th>Problem</th></tr></thead><tbody>@for (e of r.errors; track $index) { <tr><td>{{ e.row }}</td><td>{{ e.column }}</td><td>{{ e.message }}</td></tr> }</tbody></table>
          } @else {
            <p class="mb-2 text-sm font-medium">{{ r.imported ? 'Imported' : 'Ready to import' }}: {{ r.punches }} new clockings{{ r.from ? ', ' + r.from + ' to ' + r.to : '' }}.</p>
            @if (r.alreadyThere) { <p class="text-sm muted">{{ r.alreadyThere }} were already there and are not repeated.</p> }
            @if (r.unknownCodes.length) { <p class="warn mt-2">Left out, because no employee has these numbers: {{ r.unknownCodes.join(', ') }}. Set clock numbers under Shifts and rosters.</p> }
          }
        }
        <button footer type="button" class="btn-light" (click)="importing.set(false)">Close</button>
        <button footer type="button" class="btn-light" [disabled]="panel.busy() || !file()" (click)="runImport(true)">Check the file</button>
        <button footer type="button" class="btn" [disabled]="panel.busy() || !ready()" (click)="runImport(false)">Import</button>
      </app-drawer>
    }

    @if (sending()) {
      <app-drawer heading="Send to payroll" subtitle="Approved overtime and rest-day hours into a draft run" (closed)="sending.set(false)">
        @if (panel.error()) { <p class="error mb-4" role="alert">{{ panel.error() }}</p> }
        @if (panel.message()) { <p class="mb-4 rounded-lg bg-emerald-50 px-3 py-2 text-sm text-emerald-800 dark:bg-emerald-950 dark:text-emerald-200">{{ panel.message() }}</p> }
        <div class="grid gap-3 sm:grid-cols-2">
          <label class="sm:col-span-2"><span class="label">Draft run</span><select class="input" name="runId" [(ngModel)]="runId" (change)="preview.set(null)">
            @for (r of drafts(); track r.id) { <option [value]="r.id">{{ r.payGroup }} {{ r.year }} / {{ r.number }}</option> } @empty { <option value="">No draft run. Create one under Payroll runs.</option> }
          </select></label>
          <label><span class="label">Days from</span><input class="input" type="date" name="sendFrom" [(ngModel)]="sendFrom" (change)="preview.set(null)"></label>
          <label><span class="label">Days to</span><input class="input" type="date" name="sendTo" [(ngModel)]="sendTo" (change)="preview.set(null)"></label>
        </div>
        @if (preview(); as p) {
          @if (p.unapproved) { <p class="warn mt-4">{{ p.unapproved }} day(s) in this range are not approved and are left out.</p> }
          <div class="mt-4 overflow-x-auto"><table class="table">
            <thead><tr><th>Employee</th><th class="num">Overtime</th><th class="num">Rest day</th></tr></thead>
            <tbody>
              @for (r of p.rows; track r.employeeId) {
                <tr><td><span class="font-medium">{{ r.employeeName }}</span>
                  @if (r.problem) { <span class="block text-xs text-red-600">{{ r.problem }}</span> }
                  @else if (r.replaces) { <span class="block text-xs muted">Replaces {{ r.replaces }} hours already in the run</span> }</td>
                  <td class="num">{{ r.overtimeHours }}</td><td class="num">{{ r.premiumHours }}</td></tr>
              } @empty { <tr><td colspan="3" class="!py-8 text-center muted">No approved extra hours for this run.</td></tr> }
            </tbody>
          </table></div>
        }
        <button footer type="button" class="btn-light mr-auto" [disabled]="panel.busy() || !runId" (click)="takeBack()">Take back</button>
        <button footer type="button" class="btn-light" (click)="sending.set(false)">Close</button>
        <button footer type="button" class="btn-light" [disabled]="panel.busy() || !runId" (click)="runSend(false)">Preview</button>
        <button footer type="button" class="btn" [disabled]="panel.busy() || !sendable()" (click)="runSend(true)">Send</button>
      </app-drawer>
    }
  `,
})
export class TimesheetsComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  private dialog = inject(DialogService);
  private list = viewChild.required(ResourceListComponent<TimesheetDay>);
  readonly manage = this.auth.can('attendance.manage');
  readonly send = this.manage && this.auth.can('payroll.run');
  readonly state = new PageState();
  readonly panel = new PageState();
  readonly filters = FILTERS;
  readonly clock = clock;
  readonly weekday = weekday;
  from = daysFromNow(-31);
  to = daysFromNow(-1);
  show: typeof FILTERS[number] = 'All days';

  private readonly days = signal<TimesheetDay[]>([]);
  readonly totals = computed(() => {
    const days = this.days();
    const sum = (pick: (d: TimesheetDay) => number) => Math.round(days.reduce((a, d) => a + pick(d), 0) * 100) / 100;
    return [{ label: 'Overtime hours', value: sum(d => d.overtimeHours) }, { label: 'Rest-day hours', value: sum(d => d.premiumHours) },
      { label: 'Missing clockings', value: days.filter(d => d.status === 'Incomplete').length }, { label: 'Absent days', value: days.filter(d => d.status === 'Absent').length }];
  });

  readonly punching = signal<TimesheetDay | null>(null);
  readonly punches = signal<Punch[]>([]);
  private punchesChanged = false;
  punchAt = '';

  readonly importing = signal(false);
  readonly file = signal<File | null>(null);
  readonly result = signal<ClockImport | null>(null);

  readonly sending = signal(false);
  readonly drafts = signal<RunListItem[]>([]);
  readonly preview = signal<SendResult | null>(null);
  runId = '';
  sendFrom = '';
  sendTo = '';

  readonly config: Resource<TimesheetDay> = {
    singular: 'Day',
    load: async () => {
      const days = await this.api.get<TimesheetDay[]>('attendance/days', { from: this.from, to: this.to });
      this.days.set(days);
      return days.filter(d => this.show === 'All days' ? true : this.show === 'Extra hours' ? d.overtimeHours + d.premiumHours > 0
        : d.status === 'Incomplete' || d.status === 'Absent' || d.lateMinutes > 0);
    },
    id: d => d.id,
    title: d => d.employeeName,
    subtitle: d => `${weekday(d.date)} ${d.date}${d.shiftName ? ' · ' + d.shiftName : ''}`,
    tags: d => [{ text: NAME[d.status], tone: TONE[d.status] }, ...(d.isApproved ? [{ text: d.runId ? 'In payroll' : 'Approved', tone: 'badge-on' as const }] : [])],
    columns: [
      { label: 'In', value: d => clock(d.firstIn, d.date) }, { label: 'Out', value: d => clock(d.lastOut, d.date) }, { label: 'Normal', value: d => hours(d.normalHours) },
      { label: 'Overtime', value: d => hours(d.overtimeHours) }, { label: 'Rest day', value: d => hours(d.premiumHours) },
      { label: 'State', value: d => d.runId ? 'In payroll' : d.isApproved ? 'Approved' : d.status === 'Worked' ? (d.isManual ? 'Typed' : 'To approve') : NAME[d.status] },
    ],
    details: d => [['Employee', `${d.employeeName} (${d.employeeNumber})`], ['Date', `${weekday(d.date)} ${d.date}`], ['Shift', d.shiftName ?? 'Rest day'], ['Result', NAME[d.status]],
      ['First in', clock(d.firstIn, d.date)], ['Last out', clock(d.lastOut, d.date)], ['Normal hours', String(d.normalHours)], ['Overtime', String(d.overtimeHours)],
      ['Rest-day hours', String(d.premiumHours)], ['Late by', d.lateMinutes ? `${d.lateMinutes} minutes` : ''], ['Note', d.note ?? ''], ['Approved by', d.approvedBy ?? '']],
    fields: [
      { key: 'normalHours', label: 'Normal hours', type: 'number' }, { key: 'overtimeHours', label: 'Overtime hours', type: 'number' },
      { key: 'premiumHours', label: 'Rest-day hours', type: 'number' }, { key: 'note', label: 'Why are you changing it?', type: 'textarea', required: true, wide: true, max: 300 },
    ],
    model: d => ({ normalHours: d?.normalHours ?? 0, overtimeHours: d?.overtimeHours ?? 0, premiumHours: d?.premiumHours ?? 0, note: '' }),
    save: (m, d) => this.api.put(`attendance/days/${d!.id}`, { normalHours: m['normalHours'] || 0, overtimeHours: m['overtimeHours'] || 0, premiumHours: m['premiumHours'] || 0, note: m['note'] }),
    canEdit: d => this.manage && !d.runId,
    actions: [
      { label: 'Clockings', icon: 'history', run: d => this.openPunches(d) },
      { label: 'Approve', icon: 'check', show: d => this.manage && !d.isApproved && d.status !== 'Incomplete', run: d => this.approve(d, true) },
      { label: 'Undo approval', icon: 'close', show: d => this.manage && d.isApproved && !d.runId, run: d => this.approve(d, false) },
      { label: 'Use the clockings again', icon: 'logout', show: d => this.manage && d.isManual && !d.runId, run: d => this.reset(d) },
    ],
  };

  reload(): void { void this.list().reload(); }

  async calculate(): Promise<void> {
    let done = { days: 0, incomplete: 0, kept: 0 };
    if (!await this.state.run(async () => done = await this.api.post('attendance/calculate', { from: this.from, to: this.to }))) return;
    await this.list().reload();
    this.state.message.set(`${done.days} days worked out${done.incomplete ? `, ${done.incomplete} with a missing clocking` : ''}${done.kept ? `, ${done.kept} left as approved or typed` : ''}.`);
  }

  async approveAll(): Promise<void> {
    if (!await this.dialog.confirm(`Approve every complete day from ${this.from} to ${this.to}?`, 'Approve')) return;
    let done = { changed: 0, incomplete: 0 };
    if (!await this.state.run(async () => done = await this.api.post('attendance/approve', { from: this.from, to: this.to, approve: true }))) return;
    await this.list().reload();
    this.state.message.set(`${done.changed} days approved${done.incomplete ? `. ${done.incomplete} with a missing clocking were left` : ''}.`);
  }

  async approve(day: TimesheetDay, approve: boolean): Promise<void> {
    if (await this.list().state.run(() => this.api.post('attendance/approve', { from: day.date, to: day.date, ids: [day.id], approve }))) await this.list().reload();
  }

  async reset(day: TimesheetDay): Promise<void> {
    if (await this.list().state.run(() => this.api.post(`attendance/days/${day.id}/reset`, {}))) await this.list().reload();
  }

  async openPunches(day: TimesheetDay): Promise<void> {
    this.panel.error.set('');
    this.punches.set([]);
    this.punchesChanged = false;
    this.punchAt = `${day.date}T17:00`;
    this.punching.set(day);
    await this.panel.run(() => this.loadPunches(day));
  }

  private async loadPunches(day: TimesheetDay): Promise<void> {
    this.punches.set(await this.api.get<Punch[]>('attendance/punches', { employeeId: day.employeeId, date: day.date }));
  }

  async addPunch(day: TimesheetDay): Promise<void> {
    await this.panel.run(async () => {
      await this.api.post('attendance/punches', { employeeId: day.employeeId, at: this.punchAt });
      this.punchesChanged = true;
      await this.loadPunches(day);
    });
  }

  async removePunch(day: TimesheetDay, punch: Punch): Promise<void> {
    await this.panel.run(async () => {
      await this.api.delete(`attendance/punches/${punch.id}`);
      this.punchesChanged = true;
      await this.loadPunches(day);
    });
  }

  async closePunches(): Promise<void> {
    const day = this.punching();
    this.punching.set(null);
    if (!day || !this.punchesChanged || day.isApproved || day.isManual || day.runId) return;
    if (await this.list().state.run(() => this.api.post(`attendance/days/${day.id}/reset`, {}))) await this.list().reload();
  }

  startImport(): void {
    this.panel.error.set('');
    this.file.set(null);
    this.result.set(null);
    this.importing.set(true);
  }

  pick(event: Event): void {
    this.file.set((event.target as HTMLInputElement).files?.[0] ?? null);
    this.result.set(null);
  }

  /** Importing is offered only after the same file passed the check. */
  ready(): boolean { const r = this.result(); return !!r && !r.imported && !r.errors.length; }

  async runImport(checkOnly: boolean): Promise<void> {
    const form = new FormData();
    form.append('file', this.file()!);
    this.result.set(null);
    await this.panel.run(async () => this.result.set(await this.api.upload<ClockImport>(`attendance/import?checkOnly=${checkOnly}`, form)));
    const r = this.result();
    if (!r?.imported || !r.from || !r.to) return;
    // show the days the file covers, as far as one view reaches
    this.to = r.to < daysFromNow(-1) ? r.to : daysFromNow(-1);
    const earliest = new Date(this.to + 'T00:00:00Z');
    earliest.setUTCDate(earliest.getUTCDate() - 61);
    this.from = r.from > earliest.toISOString().slice(0, 10) ? r.from : earliest.toISOString().slice(0, 10);
    await this.list().reload();
  }

  async startSend(): Promise<void> {
    this.panel.error.set('');
    this.panel.message.set('');
    this.preview.set(null);
    this.sendFrom = this.from;
    this.sendTo = this.to;
    this.sending.set(true);
    await this.panel.run(async () => {
      const year = new Date().getFullYear();
      const runs = (await Promise.all([year - 1, year, year + 1].map(y => this.api.get<RunListItem[]>('payroll-runs', { year: y })))).flat();
      this.drafts.set(runs.filter(r => r.status === 'Draft'));
      this.runId = this.drafts()[0]?.id ?? '';
    });
  }

  sendable(): boolean { const p = this.preview(); return !!p && !p.applied && p.rows.some(r => !r.problem); }

  async runSend(apply: boolean): Promise<void> {
    await this.panel.run(async () => this.preview.set(await this.api.post<SendResult>('attendance/send', { runId: this.runId, from: this.sendFrom, to: this.sendTo, apply })));
    if (apply && this.preview()?.applied) {
      this.panel.message.set('Sent. Calculate the run to see the pay.');
      await this.list().reload();
    }
  }

  async takeBack(): Promise<void> {
    if (!await this.dialog.confirm('Remove the timesheet hours from this run?', 'Take back')) return;
    if (!await this.panel.run(() => this.api.post(`attendance/take-back/${this.runId}`, {}), 'Hours removed from the run.')) return;
    this.preview.set(null);
    await this.list().reload();
  }
}
