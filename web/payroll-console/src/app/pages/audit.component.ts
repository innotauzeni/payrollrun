import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuditEntry, Paged } from '../core/models';
import { MessagesComponent } from '../shared/messages.component';
import { PageState, utc } from '../shared/page';
import { PageHeaderComponent } from '../shared/page-header.component';

@Component({
  selector: 'app-audit',
  imports: [PageHeaderComponent, FormsModule, MessagesComponent, DatePipe],
  template: `
    <app-page-header heading="Audit log" icon="history" subtitle="Who did what, and when"></app-page-header>
    <app-messages [state]="state" />
    <form class="mb-4 flex max-w-md gap-2" (ngSubmit)="load(1)">
      <input class="input" name="search" [(ngModel)]="search" placeholder="Search action, user or details" aria-label="Search">
      <button class="btn" [disabled]="state.busy()">Search</button>
    </form>
    <div class="card overflow-x-auto">
      <table class="table">
        <thead><tr><th>When</th><th>User</th><th>Action</th><th>Details</th><th>Address</th></tr></thead>
        <tbody>
          @for (a of data()?.items; track a.id) {
            <tr><td class="whitespace-nowrap">{{ utc(a.createdAt) | date: 'medium' }}</td><td>{{ a.userName }}</td><td>{{ a.action }}</td><td>{{ a.details }}</td><td>{{ a.ipAddress }}</td></tr>
          } @empty { <tr><td colspan="5" class="muted">Nothing found.</td></tr> }
        </tbody>
      </table>
      @if (data(); as d) {
        <div class="mt-3 flex items-center justify-between text-sm muted">
          <span>{{ d.total }} entries</span>
          <div class="flex gap-2">
            <button type="button" class="btn-light" [disabled]="d.page <= 1" (click)="load(d.page - 1)">Previous</button>
            <button type="button" class="btn-light" [disabled]="d.page * d.pageSize >= d.total" (click)="load(d.page + 1)">Next</button>
          </div>
        </div>
      }
    </div>
  `,
})
export class AuditComponent {
  private api = inject(Api);
  readonly utc = utc;
  readonly state = new PageState();
  readonly data = signal<Paged<AuditEntry> | null>(null);
  search = '';

  constructor() { void this.load(1); }

  async load(page: number): Promise<void> {
    await this.state.run(async () => this.data.set(await this.api.get<Paged<AuditEntry>>('audit', { search: this.search, page })));
  }
}
