import { Component, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Company, Role, User } from '../core/models';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState, utc } from '../shared/page';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

const when = (value?: string | null) => value ? new Date(utc(value)).toLocaleString() : 'Never';
const spaced = (name: string) => name.replace(/([a-z])([A-Z])/g, '$1 $2');

@Component({
  selector: 'app-users',
  imports: [FormsModule, DrawerComponent, IconComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Users" icon="users" subtitle="Who can sign in and what they may do" />
    <app-resource-list [config]="config" />

    @if (changing(); as user) {
      <app-drawer heading="Change password" [subtitle]="user.name + ' ' + user.surname + ' · ' + user.userName" (closed)="changing.set(null)">
        @if (state.error()) { <p class="error mb-4" role="alert">{{ state.error() }}</p> }
        <form id="password-form" class="space-y-4" (ngSubmit)="setPassword(user)">
          <label class="block"><span class="label">New password</span><input class="input" type="password" name="newPassword" [(ngModel)]="password" autocomplete="new-password">
            <span class="mt-1 block text-xs muted">At least 10 characters, with upper and lower case letters, a digit and a symbol.</span></label>
          <label class="block"><span class="label">New password again</span><input class="input" type="password" name="repeatPassword" [(ngModel)]="repeat" autocomplete="new-password"></label>
          @if (repeat && repeat !== password) { <p class="error">The two passwords differ.</p> }
          <label class="flex items-center gap-3 text-sm"><input type="checkbox" class="switch" name="mustChange" [(ngModel)]="mustChange">
            <span><span class="font-medium">Ask them to change it at the next sign-in</span><span class="block text-xs muted">Recommended: then only they know it.</span></span></label>
        </form>
        <button footer type="button" class="btn-light" (click)="changing.set(null)">Cancel</button>
        <button footer type="submit" form="password-form" class="btn" [disabled]="state.busy() || !password || password !== repeat"><app-icon name="key" [size]="16" />Change password</button>
      </app-drawer>
    }

    @if (sharing(); as user) {
      <app-drawer heading="Other companies" [subtitle]="user.name + ' ' + user.surname + ' · ' + (user.clientName ?? '')" (closed)="sharing.set(null)">
        @if (state.error()) { <p class="error mb-4" role="alert">{{ state.error() }}</p> }
        <p class="warn mb-4">The user gets the same roles in every company ticked, including its salaries if their roles show salaries. Only the platform operator can then change this user.</p>
        <div class="grid gap-2">
          @for (c of otherCompanies(user); track c.id) {
            <label class="flex cursor-pointer items-center gap-3 rounded-lg border border-slate-200 px-3 py-2 text-sm dark:border-slate-700" [class.picked]="shared().includes(c.id)">
              <input type="checkbox" class="switch" [checked]="shared().includes(c.id)" (change)="share(c.id)">{{ c.name }}</label>
          } @empty { <p class="text-sm muted">There are no other companies.</p> }
        </div>
        <button footer type="button" class="btn-light" (click)="sharing.set(null)">Cancel</button>
        <button footer type="button" class="btn" [disabled]="state.busy()" (click)="saveShared(user)"><app-icon name="check" [size]="16" />Save</button>
      </app-drawer>
    }
  `,
})
export class UsersComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  private platform = !this.auth.user()?.clientId;
  private list = viewChild.required(ResourceListComponent<User>);
  private roles: Role[] = [];
  private companies: Company[] = [];
  readonly state = new PageState();
  readonly changing = signal<User | null>(null);
  readonly sharing = signal<User | null>(null);
  readonly shared = signal<string[]>([]);
  password = '';
  repeat = '';
  mustChange = true;

  readonly config: Resource<User> = {
    singular: 'User',
    load: async () => {
      if (this.platform && this.auth.can('clients.manage')) this.companies = await this.api.get<Company[]>('clients');
      this.roles = await this.api.get<Role[]>('users/roles');
      return this.api.get<User[]>('users');
    },
    id: u => u.id,
    title: u => `${u.name} ${u.surname}`,
    subtitle: u => u.email,
    active: u => u.isActive,
    tags: u => [u.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Inactive', tone: 'badge-off' },
      ...(u.mustChangePassword ? [{ text: 'Temporary password', tone: 'badge-warn' as const }] : [])],
    columns: [
      { label: 'Username', value: u => u.userName },
      ...(this.platform ? [{ label: 'Company', value: (u: User) => u.clientName ?? 'Platform' }] : []),
      { label: 'Roles', value: u => u.roles.map(spaced).join(', ') },
      { label: 'Last sign-in', value: u => when(u.lastLoginAt) },
      { label: 'Status', value: u => u.isActive ? 'Active' : 'Inactive' },
    ],
    details: u => [['Name', `${u.name} ${u.surname}`], ['Email', u.email], ['Username', u.userName], ['Phone', u.phone ?? ''],
      ['Company', u.clientName ?? 'Platform operator'], ['Roles', u.roles.map(spaced).join(', ')], ['Last sign-in', when(u.lastLoginAt)], ['Created', when(u.createdAt)]],
    fields: [
      { key: 'clientId', label: 'Company', type: 'select', wide: true, show: (_, editing) => this.platform && !editing,
        options: () => [{ value: '', label: 'None (platform operator)' }, ...this.companies.map(c => ({ value: c.id, label: c.name }))] },
      { key: 'name', label: 'Name', required: true, max: 100 },
      { key: 'surname', label: 'Surname', required: true, max: 100 },
      { key: 'email', label: 'Email', type: 'email', required: true, max: 256 },
      { key: 'userName', label: 'Username', max: 256, hint: 'Used to sign in, like the email. Leave empty to use the email.' },
      { key: 'phone', label: 'Phone', max: 50 },
      { key: 'temporaryPassword', label: 'Temporary password', type: 'password', required: true, show: (_, editing) => !editing, hint: 'They change it at the first sign-in.' },
      // a user inside a company gets company roles; a user without one gets platform roles
      { key: 'roles', label: 'Roles', type: 'multi', required: true,
        options: m => this.roles.filter(r => r.level === (m['clientId'] || !this.platform ? 'client' : 'platform')).map(r => ({ value: r.name, label: spaced(r.name) })) },
      { key: 'isActive', label: 'Active', type: 'checkbox', hint: 'An inactive user cannot sign in.', show: (_, editing) => editing },
    ],
    model: u => ({
      clientId: u?.clientId ?? '', name: u?.name ?? '', surname: u?.surname ?? '', email: u?.email ?? '', userName: u?.userName ?? '', phone: u?.phone ?? '',
      temporaryPassword: '', roles: [...(u?.roles ?? [])], isActive: u?.isActive ?? true,
    }),
    save: (m, u) => {
      if (!u) {
        // roles ticked before the company was changed are dropped
        const level = m['clientId'] || !this.platform ? 'client' : 'platform';
        const roles = (m['roles'] as string[]).filter(n => this.roles.some(r => r.name === n && r.level === level));
        return this.api.post('users', { ...m, roles, clientId: m['clientId'] || null });
      }
      // a username that was just the old email follows the new one
      const userName = m['userName'] === u.email && m['email'] !== u.email ? m['email'] : m['userName'];
      return this.api.put(`users/${u.id}`, { name: m['name'], surname: m['surname'], email: m['email'], userName, phone: m['phone'], roles: m['roles'], isActive: m['isActive'] });
    },
    remove: u => this.api.delete(`users/${u.id}`),
    canCreate: true,
    canEdit: u => u.id !== this.auth.user()?.id,
    canDelete: u => u.id !== this.auth.user()?.id,
    actions: [
      { label: 'Change password', icon: 'key', show: u => u.id !== this.auth.user()?.id, run: u => this.startPassword(u) },
      { label: 'Other companies', icon: 'building', show: u => this.platform && !!u.clientId && this.auth.can('plans.manage'), run: u => this.startSharing(u) },
    ],
  };

  otherCompanies(user: User): Company[] { return this.companies.filter(c => c.id !== user.clientId); }
  share(id: string): void { this.shared.update(list => list.includes(id) ? list.filter(x => x !== id) : [...list, id]); }

  async startSharing(user: User): Promise<void> {
    this.state.error.set('');
    await this.list().state.run(async () => {
      this.shared.set(await this.api.get<string[]>(`users/${user.id}/companies`));
      this.sharing.set(user);
    });
  }

  async saveShared(user: User): Promise<void> {
    if (!await this.state.run(() => this.api.put(`users/${user.id}/companies`, this.shared()))) return;
    this.sharing.set(null);
    this.list().state.message.set(`Companies saved for ${user.name}. They see the change at their next sign-in.`);
  }

  startPassword(user: User): void {
    this.password = '';
    this.repeat = '';
    this.mustChange = true;
    this.state.error.set('');
    this.changing.set(user);
  }

  async setPassword(user: User): Promise<void> {
    if (!this.password || this.password !== this.repeat) return;
    const ok = await this.state.run(() => this.api.post(`users/${user.id}/reset-password`, { temporaryPassword: this.password, mustChange: this.mustChange }));
    if (!ok) return;
    this.changing.set(null);
    await this.list().reload();
    this.list().state.message.set(`Password changed for ${user.name}. Their other sessions have ended.`);
  }
}
