import { Component, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { MessagesComponent } from '../shared/messages.component';
import { PageState } from '../shared/page';
import { ThemeToggleComponent } from '../shared/theme-toggle.component';

@Component({
  selector: 'app-change-password',
  imports: [FormsModule, MessagesComponent, RouterLink, ThemeToggleComponent],
  template: `
    <div class="flex min-h-screen items-center justify-center bg-linear-to-br from-brand-950 via-brand-900 to-slate-900 p-4">
      <app-theme-toggle class="fixed top-4 right-4 rounded-lg bg-white shadow dark:bg-slate-900" />
      <form class="card w-full max-w-sm !p-8 shadow-2xl" (ngSubmit)="submit()">
        <h1 class="mb-1 text-xl font-semibold">Change password</h1>
        <p class="mb-5 text-sm muted">At least 10 characters, with upper and lower case letters, a digit and a symbol.</p>
        <app-messages [state]="state" />
        <label class="label" for="current">Current password</label>
        <input id="current" class="input mb-3" type="password" name="current" [(ngModel)]="current" autocomplete="current-password" required>
        <label class="label" for="next">New password</label>
        <input id="next" class="input mb-3" type="password" name="next" [(ngModel)]="next" autocomplete="new-password" required>
        <label class="label" for="again">New password again</label>
        <input id="again" class="input mb-5" type="password" name="again" [(ngModel)]="again" autocomplete="new-password" required>
        @if (again && again !== next) { <p class="error mb-3">The two new passwords differ.</p> }
        <button class="btn w-full" [disabled]="state.busy() || !current || !next || next !== again">Change password</button>
        @if (auth.user()?.mustChangePassword) {
          <button type="button" class="mt-3 block w-full cursor-pointer text-center text-sm muted" (click)="auth.logout()">Sign out</button>
        } @else {
          <a routerLink="/" class="mt-3 block text-center text-sm muted">Cancel</a>
        }
      </form>
    </div>
  `,
})
export class ChangePasswordComponent {
  readonly auth = inject(AuthService);
  private router = inject(Router);
  readonly state = new PageState();
  current = '';
  next = '';
  again = '';

  async submit(): Promise<void> {
    if (await this.state.run(() => this.auth.changePassword(this.current, this.next))) await this.router.navigateByUrl('/');
  }
}
