import { DecimalPipe } from '@angular/common';
import { Component, inject, input, OnInit, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { today } from '../../core/leave.models';
import { RunListItem } from '../../core/run.models';
import { DrawerComponent } from '../../shared/drawer.component';
import { IconComponent } from '../../shared/icon.component';
import { PageState } from '../../shared/page';

interface FinalPay {
  workingDaysInMonth: number; leave: { leaveTypeId: string; leaveType: string; days: number }[];
  basic: { currency: string; basic: number; dailyRate: number }[]; loans: { name: string; currency: string; balance: number }[];
}

@Component({
  selector: 'app-end-employment',
  imports: [DecimalPipe, FormsModule, DrawerComponent, IconComponent],
  template: `
    <app-drawer heading="End employment" [subtitle]="name()" (closed)="closed.emit()">
      @if (state.error()) { <p class="error mb-4" role="alert">{{ state.error() }}</p> }
      <form id="end-form" class="grid gap-4 sm:grid-cols-2" (ngSubmit)="save()">
        <label><span class="label">Last day</span><input class="input" type="date" name="date" [(ngModel)]="date" (change)="load()"></label>
        <label><span class="label">Reason</span><input class="input" name="reason" maxlength="300" [(ngModel)]="reason"></label>
        <label class="sm:col-span-2"><span class="label">Final pay goes into (draft run)</span>
          <select class="input" name="runId" [(ngModel)]="runId"><option value="">No run chosen</option>@for (r of drafts(); track r.id) { <option [value]="r.id">{{ r.payGroup }} {{ r.year }} / {{ r.number }}</option> }</select></label>

        @if (figures(); as f) {
          <div class="panel rounded-xl p-3 text-sm sm:col-span-2">
            <p class="mb-1 font-semibold">As at the last day</p>
            @for (b of f.basic; track b.currency) { <p>Basic {{ b.currency }} {{ b.basic | number: '1.2-2' }} · daily rate {{ b.dailyRate | number: '1.2-2' }} ({{ f.workingDaysInMonth }} working days)</p> }
            @for (l of f.leave; track l.leaveTypeId) { <p>{{ l.leaveType }}: {{ l.days }} days</p> } @empty { <p class="muted">No paid leave types.</p> }
            @for (l of f.loans; track $index) { <p>Loan "{{ l.name }}": {{ l.currency }} {{ l.balance | number: '1.2-2' }} outstanding</p> }
          </div>
          @if (f.leave.length) {
            <label><span class="label">Leave to pay out</span>
              <select class="input" name="leaveTypeId" [(ngModel)]="leaveTypeId"><option value="">None</option>@for (l of f.leave; track l.leaveTypeId) { <option [value]="l.leaveTypeId">{{ l.leaveType }}</option> }</select></label>
            <label><span class="label">Days to pay</span><input class="input" type="number" step="0.5" min="0" name="encashDays" [(ngModel)]="encashDays" [disabled]="!leaveTypeId"></label>
          }
          @if (f.loans.length) {
            <label class="flex items-center gap-3 text-sm sm:col-span-2"><input type="checkbox" class="switch" name="settleLoans" [(ngModel)]="settleLoans"><span class="font-medium">Take the loan balances from the next pay</span></label>
          }
        }
        <p class="text-xs muted sm:col-span-2">Basic pay is prorated to the last day automatically. Add notice pay, severance or gratuity as one-off pay on the run, after checking their tax treatment.</p>
      </form>
      <button footer type="button" class="btn-light" (click)="closed.emit()">Cancel</button>
      <button footer type="submit" form="end-form" class="btn !bg-red-600" [disabled]="state.busy() || !date || !reason"><app-icon name="logout" [size]="16" />End employment</button>
    </app-drawer>
  `,
})
export class EndEmploymentComponent implements OnInit {
  private api = inject(Api);
  readonly employeeId = input.required<string>();
  readonly payGroupId = input.required<string>();
  readonly name = input.required<string>();
  readonly closed = output<void>();
  readonly saved = output<void>();
  readonly state = new PageState();
  readonly figures = signal<FinalPay | null>(null);
  readonly drafts = signal<RunListItem[]>([]);
  date = today();
  reason = '';
  runId = '';
  leaveTypeId = '';
  encashDays: number | null = null;
  settleLoans = true;

  ngOnInit(): void {
    void this.load();
    // runs are listed only for people who may see payroll
    const year = new Date().getFullYear();
    Promise.all([year, year + 1].map(y => this.api.get<RunListItem[]>('payroll-runs', { year: y })))
      .then(runs => this.drafts.set(runs.flat().filter(r => r.status === 'Draft'))).catch(() => {});
  }

  async load(): Promise<void> {
    if (!this.date) return;
    this.figures.set(null);
    await this.state.run(async () => this.figures.set(await this.api.get<FinalPay>(`pay-changes/${this.employeeId()}/final-pay`, { date: this.date })));
  }

  async save(): Promise<void> {
    const body = {
      date: this.date, reason: this.reason, runId: this.runId || null, leaveTypeId: this.leaveTypeId || null,
      encashDays: this.leaveTypeId ? this.encashDays ?? 0 : 0, settleLoans: this.settleLoans && !!this.figures()?.loans.length,
    };
    if (await this.state.run(() => this.api.post(`pay-changes/${this.employeeId()}/end-employment`, body))) this.saved.emit();
  }
}
