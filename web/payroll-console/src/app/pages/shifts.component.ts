import { Component, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { daysFromNow, Pattern, Person, RosterDay, Shift, TimeSettings, TimeSetup, WEEK, weekday } from '../core/time.models';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';
import { Field, Option, Resource, ResourceListComponent } from '../shared/resource-list.component';

const TABS = ['Shifts', 'Work patterns', 'Employees', 'Roster', 'Settings'] as const;
const short = (t: string) => t.slice(0, 5);
const activeTag = (on: boolean) => [on ? { text: 'Active', tone: 'badge-on' as const } : { text: 'Inactive', tone: 'badge-off' as const }];

@Component({
  selector: 'app-shifts',
  imports: [FormsModule, MessagesComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Shifts and rosters" icon="calendar" subtitle="Who is expected to work when" />
    <div class="mb-4 flex gap-2 overflow-x-auto pb-1" role="tablist">
      @for (t of tabs; track t) { <button type="button" role="tab" class="shrink-0" [attr.aria-selected]="tab() === t" [class.btn]="tab() === t" [class.btn-light]="tab() !== t" (click)="open(t)">{{ t }}</button> }
    </div>

    @switch (tab()) {
      @case ('Shifts') { <app-resource-list [config]="shifts" /> }
      @case ('Work patterns') { <app-resource-list [config]="patterns" /> }
      @case ('Employees') {
        <app-messages [state]="state" />
        @if (manage) {
          <section class="card mb-4 flex flex-wrap items-end gap-3">
            <label class="grow sm:max-w-xs"><span class="label">Pattern for everyone who has none</span>
              <select class="input" name="bulkPattern" [(ngModel)]="bulkPattern"><option value="">Choose a pattern</option>@for (o of patternOptions(); track o.value) { <option [value]="o.value">{{ o.label }}</option> }</select></label>
            <button type="button" class="btn" [disabled]="state.busy() || !bulkPattern" (click)="assignAll()">Assign</button>
          </section>
        }
        <app-resource-list [config]="people" />
      }
      @case ('Roster') {
        <p class="mb-3 text-sm muted">Only days that differ from the usual pattern are listed here: a swapped shift or an extra rest day.</p>
        <section class="card mb-4 flex flex-wrap items-end gap-3">
          <label class="w-40"><span class="label">From</span><input class="input" type="date" name="from" [(ngModel)]="from" (change)="reload()"></label>
          <label class="w-40"><span class="label">To</span><input class="input" type="date" name="to" [(ngModel)]="to" (change)="reload()"></label>
        </section>
        <app-resource-list [config]="roster" />
      }
      @case ('Settings') {
        <app-messages [state]="state" />
        @if (settings(); as s) {
          <form class="card grid max-w-2xl gap-4 sm:grid-cols-2" (ngSubmit)="saveSettings(s)">
            <label><span class="label">Shortest overtime, minutes</span><input class="input" type="number" min="0" max="240" name="minimumOvertimeMinutes" [(ngModel)]="s.minimumOvertimeMinutes" [disabled]="!manage"></label>
            <label><span class="label">Count overtime in steps of, minutes</span><input class="input" type="number" min="1" max="60" name="roundMinutes" [(ngModel)]="s.roundMinutes" [disabled]="!manage"></label>
            <label class="flex items-center gap-3 text-sm sm:col-span-2"><input type="checkbox" class="switch" name="countEarlyArrival" [(ngModel)]="s.countEarlyArrival" [disabled]="!manage">
              <span><span class="font-medium">Count time worked before the shift starts</span><span class="block text-xs muted">Off: arriving early earns nothing extra.</span></span></label>
            <label><span class="label">Pay overtime through</span><select class="input" name="overtimeCodeId" [(ngModel)]="s.overtimeCodeId" [disabled]="!manage"><option [ngValue]="null">Not set</option>@for (c of setup().unitCodes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }</select></label>
            <label><span class="label">Pay rest-day and holiday hours through</span><select class="input" name="premiumCodeId" [(ngModel)]="s.premiumCodeId" [disabled]="!manage"><option [ngValue]="null">Not set</option>@for (c of setup().unitCodes; track c.id) { <option [ngValue]="c.id">{{ c.name }}</option> }</select></label>
            <p class="warn sm:col-span-2">Make these earnings under Earnings and deductions (paid per unit), then give each employee their hourly rate on the Pay tab. The rate carries the premium, so check your employment council agreement for it.</p>
            @if (manage) { <div class="flex justify-end sm:col-span-2"><button class="btn" [disabled]="state.busy()">Save</button></div> }
          </form>
        }
      }
    }
  `,
})
export class ShiftsComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  private list = viewChild(ResourceListComponent);
  private staff: Person[] = [];
  readonly manage = this.auth.can('attendance.manage');
  readonly state = new PageState();
  readonly tabs = TABS;
  readonly tab = signal<typeof TABS[number]>('Shifts');
  readonly setup = signal<TimeSetup>({ shifts: [], patterns: [], unitCodes: [], settings: { minimumOvertimeMinutes: 30, roundMinutes: 15, countEarlyArrival: false, overtimeCodeId: null, premiumCodeId: null } });
  readonly settings = signal<TimeSettings | null>(null);
  bulkPattern = '';
  from = daysFromNow(-7);
  to = daysFromNow(30);

  private async loadSetup(): Promise<TimeSetup> {
    const setup = await this.api.get<TimeSetup>('attendance/setup');
    this.setup.set(setup);
    return setup;
  }

  patternOptions(): Option[] { return this.setup().patterns.filter(p => p.isActive).map(p => ({ value: p.id, label: p.name })); }
  private shiftOptions(none: string): Option[] { return [{ value: '', label: none }, ...this.setup().shifts.map(s => ({ value: s.id, label: `${s.name} (${short(s.start)}–${short(s.end)})` }))]; }
  private shiftName(id?: string | null): string { return this.setup().shifts.find(s => s.id === id)?.code ?? '—'; }

  readonly shifts: Resource<Shift> = {
    singular: 'Shift',
    load: async () => (await this.loadSetup()).shifts,
    id: s => s.id,
    title: s => s.name,
    subtitle: s => s.code,
    active: s => s.isActive,
    tags: s => activeTag(s.isActive),
    columns: [{ label: 'Starts', value: s => short(s.start) }, { label: 'Ends', value: s => short(s.end) + (s.end <= s.start ? ' next day' : '') },
      { label: 'Break', value: s => `${s.breakMinutes} min` }, { label: 'Paid hours', value: s => String(s.paidHours) }],
    details: s => [['Code', s.code], ['Starts', short(s.start)], ['Ends', short(s.end)], ['Break', `${s.breakMinutes} minutes`], ['Late allowance', `${s.graceMinutes} minutes`], ['Paid hours', String(s.paidHours)]],
    fields: [
      { key: 'code', label: 'Code', required: true, max: 20 }, { key: 'name', label: 'Name', required: true, max: 200 },
      { key: 'start', label: 'Starts', type: 'time', required: true }, { key: 'end', label: 'Ends', type: 'time', required: true, hint: 'Earlier than the start means the next day' },
      { key: 'breakMinutes', label: 'Unpaid break, minutes', type: 'number' }, { key: 'graceMinutes', label: 'Late allowance, minutes', type: 'number' },
      { key: 'isActive', label: 'Active', type: 'checkbox' },
    ],
    model: s => ({ code: s?.code ?? '', name: s?.name ?? '', start: short(s?.start ?? '08:00'), end: short(s?.end ?? '17:00'), breakMinutes: s?.breakMinutes ?? 60, graceMinutes: s?.graceMinutes ?? 10, isActive: s?.isActive ?? true }),
    save: (m, s) => {
      const body = { ...m, start: short(m['start']) + ':00', end: short(m['end']) + ':00', breakMinutes: m['breakMinutes'] || 0, graceMinutes: m['graceMinutes'] || 0 };
      return s ? this.api.put(`attendance/shifts/${s.id}`, body) : this.api.post('attendance/shifts', body);
    },
    remove: s => this.api.delete(`attendance/shifts/${s.id}`),
    canCreate: this.manage, canEdit: () => this.manage, canDelete: () => this.manage,
  };

  private dayFields: Field[] = WEEK.map((label, i) => ({ key: `d${i}`, label, type: 'select', options: () => this.shiftOptions('Rest day') }));

  readonly patterns: Resource<Pattern> = {
    singular: 'Work pattern',
    load: async () => (await this.loadSetup()).patterns,
    id: p => p.id,
    title: p => p.name,
    subtitle: p => p.code,
    active: p => p.isActive,
    tags: p => activeTag(p.isActive),
    columns: WEEK.map((label, i) => ({ label: label.slice(0, 3), value: (p: Pattern) => this.shiftName(p.days[i]) })),
    details: p => [['Code', p.code], ...WEEK.map((label, i) => [label, p.days[i] ? this.shiftName(p.days[i]) : 'Rest day'] as [string, string])],
    fields: [{ key: 'code', label: 'Code', required: true, max: 20 }, { key: 'name', label: 'Name', required: true, max: 200 }, ...this.dayFields, { key: 'isActive', label: 'Active', type: 'checkbox' }],
    model: p => ({ code: p?.code ?? '', name: p?.name ?? '', isActive: p?.isActive ?? true,
      ...Object.fromEntries(WEEK.map((_, i) => [`d${i}`, p ? p.days[i] ?? '' : i < 5 ? this.setup().shifts[0]?.id ?? '' : ''])) }),
    save: (m, p) => {
      const body = { code: m['code'], name: m['name'], isActive: m['isActive'], days: WEEK.map((_, i) => m[`d${i}`] || null) };
      return p ? this.api.put(`attendance/patterns/${p.id}`, body) : this.api.post('attendance/patterns', body);
    },
    remove: p => this.api.delete(`attendance/patterns/${p.id}`),
    canCreate: this.manage, canEdit: () => this.manage, canDelete: () => this.manage,
  };

  readonly people: Resource<Person> = {
    singular: 'Employee',
    load: async () => {
      await this.loadSetup();
      this.staff = await this.api.get<Person[]>('attendance/people');
      return this.staff.filter(p => p.current);
    },
    id: p => p.employeeId,
    title: p => p.name,
    subtitle: p => p.employeeNumber,
    tags: p => p.patternId ? [] : [{ text: 'No pattern', tone: 'badge-warn' }],
    columns: [{ label: 'Work pattern', value: p => p.patternName ?? 'None' }, { label: 'Clock number', value: p => p.clockCode ?? p.employeeNumber }],
    details: p => [['Employee', `${p.name} (${p.employeeNumber})`], ['Work pattern', p.patternName ?? 'None'], ['Clock number', p.clockCode ?? 'The employee number']],
    fields: [
      { key: 'patternId', label: 'Work pattern', type: 'select', wide: true, options: () => [{ value: '', label: 'None (no timesheets)' }, ...this.patternOptions()] },
      { key: 'clockCode', label: 'Number on the clocking machine', max: 30, wide: true, hint: 'Empty if the machine uses the employee number' },
    ],
    model: p => ({ patternId: p?.patternId ?? '', clockCode: p?.clockCode ?? '' }),
    save: (m, p) => this.api.put(`attendance/people/${p!.employeeId}`, { patternId: m['patternId'] || null, clockCode: m['clockCode'] || null }),
    canEdit: () => this.manage,
  };

  readonly roster: Resource<RosterDay> = {
    singular: 'Roster change',
    load: async () => {
      await this.loadSetup();
      this.staff = await this.api.get<Person[]>('attendance/people');
      return this.api.get<RosterDay[]>('attendance/roster', { from: this.from, to: this.to });
    },
    id: d => d.id,
    title: d => d.employeeName,
    subtitle: d => `${weekday(d.date)} ${d.date}`,
    columns: [{ label: 'Date', value: d => d.date }, { label: 'Works', value: d => d.shiftName }],
    details: d => [['Employee', d.employeeName], ['Date', `${weekday(d.date)} ${d.date}`], ['Works', d.shiftName]],
    fields: [
      { key: 'employeeId', label: 'Employee', type: 'select', required: true, wide: true, locked: (_, editing) => editing, options: () => this.staff.filter(p => p.current).map(p => ({ value: p.employeeId, label: `${p.name} (${p.employeeNumber})` })) },
      { key: 'date', label: 'Date', type: 'date', required: true, locked: (_, editing) => editing },
      { key: 'shiftId', label: 'Works', type: 'select', options: () => this.shiftOptions('Rest day') },
    ],
    model: d => ({ employeeId: d?.employeeId ?? this.staff.find(p => p.current)?.employeeId ?? '', date: d?.date ?? daysFromNow(1), shiftId: d?.shiftId ?? '' }),
    save: async m => {
      await this.api.put('attendance/roster', { employeeId: m['employeeId'], date: m['date'], shiftId: m['shiftId'] || null, usual: false });
      // a change outside the dates shown would seem to have vanished
      if (m['date'] < this.from || m['date'] > this.to) {
        const end = new Date(m['date'] + 'T00:00:00Z');
        end.setUTCDate(end.getUTCDate() + 30);
        this.from = m['date'];
        this.to = end.toISOString().slice(0, 10);
      }
    },
    remove: d => this.api.put('attendance/roster', { employeeId: d.employeeId, date: d.date, shiftId: null, usual: true }),
    canCreate: this.manage, canEdit: () => this.manage, canDelete: () => this.manage,
  };

  async open(tab: typeof TABS[number]): Promise<void> {
    this.tab.set(tab);
    this.state.error.set('');
    this.state.message.set('');
    if (tab === 'Settings') await this.state.run(async () => this.settings.set({ ...(await this.loadSetup()).settings }));
  }

  reload(): void { void this.list()?.reload(); }

  async assignAll(): Promise<void> {
    const ids = this.staff.filter(p => p.current && !p.patternId).map(p => p.employeeId);
    if (!ids.length) { this.state.message.set('Everyone already has a pattern.'); return; }
    if (!await this.state.run(() => this.api.post('attendance/people/pattern', { employeeIds: ids, patternId: this.bulkPattern }))) return;
    await this.list()?.reload();
    this.state.message.set(`Pattern given to ${ids.length} employee(s).`);
  }

  async saveSettings(settings: TimeSettings): Promise<void> {
    await this.state.run(async () => this.settings.set(await this.api.put<TimeSettings>('attendance/settings', settings)), 'Saved.');
  }
}
