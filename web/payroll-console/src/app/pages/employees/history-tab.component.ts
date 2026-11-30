import { DatePipe } from '@angular/common';
import { Component, inject, input, OnInit, signal } from '@angular/core';
import { Api } from '../../core/api.service';
import { EmployeeChange } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState, utc } from '../../shared/page';

@Component({
  selector: 'app-history-tab',
  imports: [DatePipe, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <div class="card overflow-x-auto">
      <table class="table">
        <thead><tr><th>When</th><th>Who</th><th>What</th><th>Before</th><th>After</th></tr></thead>
        <tbody>
          @for (c of list(); track $index) {
            <tr><td class="whitespace-nowrap">{{ utc(c.createdAt) | date: 'medium' }}</td><td>{{ c.userName }}</td><td>{{ c.field }}</td><td>{{ c.oldValue }}</td><td>{{ c.newValue }}</td></tr>
          } @empty { <tr><td colspan="5" class="muted">No changes recorded.</td></tr> }
        </tbody>
      </table>
    </div>
  `,
})
export class HistoryTabComponent implements OnInit {
  private api = inject(Api);
  readonly employeeId = input.required<string>();
  readonly utc = utc;
  readonly state = new PageState();
  readonly list = signal<EmployeeChange[]>([]);

  ngOnInit(): void { void this.state.run(async () => this.list.set(await this.api.get<EmployeeChange[]>(`employees/${this.employeeId()}/history`))); }
}
