import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { Picker } from '../../core/leave.models';
import { DialogService } from '../../shared/dialog.component';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

interface Access { hasAccess: boolean; email?: string; userName?: string; isActive: boolean; managerId?: string }

@Component({
  selector: 'app-access-tab',
  imports: [FormsModule, IconComponent, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    @if (access(); as a) {
      <div class="grid items-start gap-4 lg:grid-cols-2">
        <section class="card">
          <h2 class="mb-1 font-semibold">Self-service sign-in</h2>
          @if (a.hasAccess) {
            <p class="mb-3 text-sm muted">This employee can see their own payslips, leave and requests.</p>
            <dl class="mb-4 text-sm"><dt class="muted">Email</dt><dd class="font-medium">{{ a.email }}</dd><dt class="mt-2 muted">Username</dt><dd class="font-medium">{{ a.userName }}</dd></dl>
            <button type="button" class="btn-light !text-red-600" [disabled]="state.busy()" (click)="remove()">Remove access</button>
          } @else {
            <p class="mb-3 text-sm muted">Create a sign-in, or link an existing user of your company by their email.</p>
            <form class="grid gap-3" (ngSubmit)="grant()">
              <label><span class="label">Email</span><input class="input" type="email" name="accessEmail" [(ngModel)]="form.email"></label>
              <label><span class="label">Username (optional)</span><input class="input" name="accessUserName" [(ngModel)]="form.userName" autocomplete="off"></label>
              <label><span class="label">Temporary password (new sign-ins only)</span><input class="input" type="password" name="accessPassword" [(ngModel)]="form.temporaryPassword" autocomplete="new-password"></label>
              <div class="flex justify-end"><button class="btn" [disabled]="state.busy() || !form.email"><app-icon name="key" [size]="16" />Give access</button></div>
            </form>
          }
        </section>
        <section class="card">
          <h2 class="mb-1 font-semibold">Line manager</h2>
          <p class="mb-3 text-sm muted">The manager approves this employee's leave from their own sign-in.</p>
          <select class="input" aria-label="Line manager" name="managerId" [ngModel]="a.managerId ?? ''" (ngModelChange)="setManager($event)">
            <option value="">None</option>
            @for (m of managers(); track m.id) { <option [value]="m.id">{{ m.name }} ({{ m.employeeNumber }})</option> }
          </select>
        </section>
      </div>
    }
  `,
})
export class AccessTabComponent implements OnInit {
  private api = inject(Api);
  private dialog = inject(DialogService);
  readonly employeeId = input.required<string>();
  readonly email = input('');
  readonly state = new PageState();
  readonly access = signal<Access | null>(null);
  readonly managers = signal<Picker[]>([]);
  form = { email: '', userName: '', temporaryPassword: '' };

  ngOnInit(): void {
    this.form.email = this.email();
    void this.state.run(async () => {
      this.managers.set((await this.api.get<Picker[]>('pay-changes/employees')).filter(e => e.current && e.id !== this.employeeId()));
      this.access.set(await this.api.get<Access>(this.url()));
    });
  }

  async grant(): Promise<void> {
    await this.state.run(async () => this.access.set(await this.api.post<Access>(this.url(),
      { email: this.form.email, userName: this.form.userName || null, temporaryPassword: this.form.temporaryPassword || null })), 'Access given.');
    this.form.temporaryPassword = '';
  }

  async remove(): Promise<void> {
    if (!await this.dialog.confirm('Remove this employee\'s self-service access?', 'Remove')) return;
    await this.state.run(async () => {
      await this.api.delete(this.url());
      this.access.set(await this.api.get<Access>(this.url()));
    }, 'Access removed.');
  }

  async setManager(id: string): Promise<void> {
    await this.state.run(async () => this.access.set(await this.api.put<Access>(`${this.url()}/manager`, id || null)), 'Manager saved.');
  }

  private url(): string { return `employees/${this.employeeId()}/access`; }
}
