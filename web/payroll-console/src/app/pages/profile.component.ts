import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from '../core/auth.service';
import { ThemeService } from '../core/theme.service';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState, utc } from '../shared/page';

@Component({
  selector: 'app-profile',
  imports: [FormsModule, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="My profile" icon="users" subtitle="Your details and how you sign in" />
    @if (auth.user(); as me) {
      <section class="card mb-5 !p-0">
        <div class="h-24 rounded-t-2xl bg-linear-to-r from-brand-700 to-brand-950"></div>
        <div class="flex flex-wrap items-end gap-4 px-5 pb-5">
          <span class="-mt-10 flex h-20 w-20 items-center justify-center rounded-2xl border-4 border-white bg-brand-600 text-2xl font-semibold text-white dark:border-slate-900">{{ initials() }}</span>
          <div class="min-w-0 flex-1 pt-3">
            <h2 class="truncate text-xl font-semibold">{{ me.name }} {{ me.surname }}</h2>
            <p class="truncate text-sm muted">{{ me.clientName ?? 'Platform operator' }}</p>
          </div>
          <div class="flex flex-wrap gap-2">@for (r of me.roles; track r) { <span class="badge badge-on">{{ r }}</span> }</div>
        </div>
        <dl class="grid gap-4 border-t border-slate-100 p-5 text-sm sm:grid-cols-2 lg:grid-cols-4 dark:border-slate-800">
          <div><dt class="muted">Username</dt><dd class="font-medium break-words">{{ me.userName }}</dd></div>
          <div><dt class="muted">Email</dt><dd class="font-medium break-words">{{ me.email }}</dd></div>
          <div><dt class="muted">Last sign-in</dt><dd class="font-medium">{{ when(me.lastLoginAt) }}</dd></div>
          <div><dt class="muted">Member since</dt><dd class="font-medium">{{ when(me.createdAt) }}</dd></div>
        </dl>
      </section>

      <div class="grid items-start gap-5 xl:grid-cols-[3fr_2fr]">
        <form class="card" (ngSubmit)="saveDetails()">
          <h2 class="mb-1 font-semibold">Personal details</h2>
          <p class="mb-4 text-sm muted">You can sign in with your username or your email.</p>
          <app-messages [state]="details" />
          <div class="grid gap-4 sm:grid-cols-2">
            <label><span class="label">Name</span><input class="input" name="name" [(ngModel)]="form.name" maxlength="100" required></label>
            <label><span class="label">Surname</span><input class="input" name="surname" [(ngModel)]="form.surname" maxlength="100" required></label>
            <label><span class="label">Username</span><input class="input" name="userName" [(ngModel)]="form.userName" maxlength="256" autocapitalize="none" spellcheck="false" autocomplete="username">
              <span class="mt-1 block text-xs muted">Letters, digits, dots, dashes or underscores.</span></label>
            <label><span class="label">Email</span><input class="input" type="email" name="email" [(ngModel)]="form.email" maxlength="256" required></label>
            <label><span class="label">Phone</span><input class="input" name="phone" [(ngModel)]="form.phone" maxlength="50"></label>
            @if (identityChanged()) {
              <label class="sm:col-span-2"><span class="label">Current password, to confirm the new email or username</span>
                <input class="input" type="password" name="confirmPassword" [(ngModel)]="form.currentPassword" autocomplete="current-password" required></label>
            }
          </div>
          <div class="mt-5 flex flex-wrap justify-end gap-2">
            <button type="button" class="btn-light" (click)="reset()">Discard</button>
            <button class="btn" [disabled]="details.busy() || !form.name || !form.surname || !form.email || (identityChanged() && !form.currentPassword)"><app-icon name="check" [size]="16" />Save details</button>
          </div>
        </form>

        <div class="space-y-5">
          <form class="card" (ngSubmit)="changePassword()">
            <h2 class="mb-1 flex items-center gap-2 font-semibold"><app-icon name="lock" />Password</h2>
            <p class="mb-4 text-sm muted">At least 10 characters, with upper and lower case letters, a digit and a symbol.</p>
            <app-messages [state]="password" />
            <label class="mb-3 block"><span class="label">Current password</span><input class="input" type="password" name="current" [(ngModel)]="current" autocomplete="current-password"></label>
            <label class="mb-3 block"><span class="label">New password</span><input class="input" type="password" name="next" [(ngModel)]="next" autocomplete="new-password"></label>
            <label class="mb-3 block"><span class="label">New password again</span><input class="input" type="password" name="again" [(ngModel)]="again" autocomplete="new-password"></label>
            @if (again && again !== next) { <p class="error mb-3">The two new passwords differ.</p> }
            <div class="flex justify-end"><button class="btn" [disabled]="password.busy() || !current || !next || next !== again">Change password</button></div>
          </form>
          <section class="card flex items-center gap-3">
            <div class="flex-1"><h2 class="font-semibold">Dark theme</h2><p class="text-sm muted">Remembered on this device.</p></div>
            <input type="checkbox" class="switch" aria-label="Dark theme" [checked]="theme.dark()" (change)="theme.toggle()">
          </section>
        </div>
      </div>
    }
  `,
})
export class ProfileComponent {
  readonly auth = inject(AuthService);
  readonly theme = inject(ThemeService);
  readonly details = new PageState();
  readonly password = new PageState();
  form = this.fromUser();
  current = '';
  next = '';
  again = '';

  initials(): string { const u = this.auth.user(); return `${u?.name?.[0] ?? ''}${u?.surname?.[0] ?? ''}`.toUpperCase(); }
  when(value?: string): string { return value ? new Date(utc(value)).toLocaleString() : '—'; }

  identityChanged(): boolean {
    const u = this.auth.user();
    return !!u && (this.form.email.trim() !== u.email || (this.form.userName.trim() || this.form.email.trim()) !== u.userName);
  }

  reset(): void { this.form = this.fromUser(); }

  async saveDetails(): Promise<void> {
    const u = this.auth.user()!;
    // a username that was just the old email follows the new one
    const userName = this.form.userName === u.email && this.form.email !== u.email ? this.form.email : this.form.userName;
    if (await this.details.run(() => this.auth.updateProfile({ ...this.form, userName }), 'Your details are saved.')) this.reset();
  }

  async changePassword(): Promise<void> {
    if (!this.current || !this.next || this.next !== this.again) return;
    if (await this.password.run(() => this.auth.changePassword(this.current, this.next), 'Password changed. Your other sessions have ended.'))
      this.current = this.next = this.again = '';
  }

  private fromUser() {
    const u = this.auth.user();
    return { name: u?.name ?? '', surname: u?.surname ?? '', email: u?.email ?? '', userName: u?.userName ?? '', phone: u?.phone ?? '', currentPassword: '' };
  }
}
