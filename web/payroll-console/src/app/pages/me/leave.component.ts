import { Component, inject, signal, viewChild } from '@angular/core';
import { Api } from '../../core/api.service';
import { today } from '../../core/leave.models';
import { LeaveRow, MyLeave, MyOptions, STATUS_TONE } from '../../core/self.models';
import { DialogService } from '../../shared/dialog.component';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { PageState } from '../../shared/page';
import { Resource, ResourceListComponent } from '../../shared/resource-list.component';

@Component({
  selector: 'app-my-leave',
  imports: [IconComponent, MessagesComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="My leave" icon="calendar" subtitle="Apply and follow your requests" />
    @if (team().length) {
      <section class="card mb-5">
        <h2 class="mb-3 font-semibold">Waiting for your approval</h2>
        <app-messages [state]="state" />
        <ul class="space-y-2">
          @for (l of team(); track l.id) {
            <li class="flex flex-wrap items-center gap-3 rounded-xl border border-slate-200 p-3 dark:border-slate-800">
              <div class="min-w-0 flex-1"><p class="font-semibold">{{ l.employeeName }}</p><p class="text-sm muted">{{ l.leaveType }} · {{ l.startDate }} to {{ l.endDate }} · {{ l.days }} day(s){{ l.note ? ' · ' + l.note : '' }}</p></div>
              <button type="button" class="btn-light" [disabled]="state.busy()" (click)="decide(l, false)"><app-icon name="close" [size]="16" />Reject</button>
              <button type="button" class="btn" [disabled]="state.busy()" (click)="decide(l, true)"><app-icon name="check" [size]="16" />Approve</button>
            </li>
          }
        </ul>
      </section>
    }
    <app-resource-list [config]="config" />
  `,
})
export class MyLeaveComponent {
  private api = inject(Api);
  private dialog = inject(DialogService);
  private list = viewChild.required(ResourceListComponent<LeaveRow>);
  private options: MyOptions = { leaveTypes: [], banks: [], currencies: [] };
  readonly state = new PageState();
  readonly team = signal<LeaveRow[]>([]);

  readonly config: Resource<LeaveRow> = {
    singular: 'Leave request',
    load: async () => {
      this.options = await this.api.get<MyOptions>('self/options');
      const leave = await this.api.get<MyLeave>('self/leave');
      this.team.set(leave.team);
      return leave.mine;
    },
    id: l => l.id,
    title: l => l.leaveType,
    subtitle: l => `${l.number ? l.number + ' · ' : ''}${l.startDate} to ${l.endDate}`,
    tags: l => [{ text: l.status, tone: STATUS_TONE[l.status] }],
    columns: [{ label: 'Days', value: l => String(l.days) }, { label: 'State', value: l => l.status }, { label: 'Decided by', value: l => l.decidedBy ?? '' }],
    details: l => [['Leave', l.leaveType], ['First day', l.startDate], ['Last day', l.endDate], ['Working days', String(l.days)], ['State', l.status], ['Note', l.note ?? ''], ['Decided by', l.decidedBy ?? '']],
    fields: [
      { key: 'leaveTypeId', label: 'Leave type', type: 'select', required: true, wide: true, options: () => this.options.leaveTypes.map(t => ({ value: t.id, label: t.name + (t.isPaid ? '' : ' (unpaid)') })) },
      { key: 'startDate', label: 'First day', type: 'date', required: true },
      { key: 'endDate', label: 'Last day', type: 'date', required: true, hint: 'Weekends and public holidays are not counted.' },
      { key: 'note', label: 'Note for your manager', type: 'textarea', wide: true, max: 300 },
    ],
    model: () => ({ leaveTypeId: this.options.leaveTypes[0]?.id ?? '', startDate: today(), endDate: today(), note: '' }),
    save: m => this.api.post('self/leave', m),
    canCreate: true,
    canEdit: () => false,
    actions: [{ label: 'Withdraw', icon: 'close', show: l => l.status === 'Pending', run: l => this.withdraw(l) }],
  };

  async withdraw(l: LeaveRow): Promise<void> {
    if (!await this.dialog.confirm(`Withdraw your ${l.leaveType} from ${l.startDate}?`, 'Withdraw')) return;
    if (await this.list().state.run(() => this.api.post(`self/leave/${l.id}/cancel`, {}))) await this.list().reload();
  }

  async decide(l: LeaveRow, approve: boolean): Promise<void> {
    if (!await this.dialog.confirm(`${approve ? 'Approve' : 'Reject'} ${l.days} day(s) of ${l.leaveType} for ${l.employeeName}?`, approve ? 'Approve' : 'Reject')) return;
    await this.state.run(async () => this.team.set((await this.api.post<MyLeave>(`self/team-leave/${l.id}`, approve)).team), `Leave ${approve ? 'approved' : 'rejected'}.`);
  }
}
