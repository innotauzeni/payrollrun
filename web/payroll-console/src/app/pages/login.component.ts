import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { AppearanceService } from '../core/appearance.service';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageState } from '../shared/page';
import { ThemeToggleComponent } from '../shared/theme-toggle.component';

@Component({
  selector: 'app-login',
  imports: [FormsModule, RouterLink, IconComponent, MessagesComponent, ThemeToggleComponent],
  template: `
    <div class="grid min-h-screen lg:grid-cols-[1.1fr_1fr]">
      <section class="hero relative hidden flex-col justify-between overflow-hidden p-12 text-white lg:flex" aria-hidden="true">
        <div class="flex items-center gap-3"><span class="flex h-12 w-12 items-center justify-center rounded-2xl bg-white/15 text-2xl font-extrabold ring-1 ring-white/25 backdrop-blur">{{ appearance.systemName().charAt(0) }}</span><span class="text-xl font-bold">{{ appearance.systemName() }}</span></div>
        <div class="anim-rise max-w-lg">
          <p class="text-4xl leading-tight font-extrabold tracking-tight">Payroll that adds up,<br>every pay day.</p>
          <p class="mt-4 text-lg text-white/70">Multi-currency pay, statutory returns, leave, time and self-service in one place.</p>
          <ul class="mt-10 space-y-4">
            @for (f of features; track f.title) {
              <li class="flex items-center gap-4 rounded-2xl bg-white/10 p-4 ring-1 ring-white/15 backdrop-blur">
                <span class="flex h-11 w-11 items-center justify-center rounded-xl bg-white/15"><app-icon [name]="f.icon" [size]="22" /></span>
                <span><span class="block font-semibold">{{ f.title }}</span><span class="block text-sm text-white/70">{{ f.text }}</span></span>
              </li>
            }
          </ul>
        </div>
        <p class="text-sm text-white/50">Your records are private to your company.</p>
      </section>
      <section class="relative flex items-center justify-center p-5">
        <app-theme-toggle class="fixed top-4 right-4 rounded-xl bg-white shadow-md dark:bg-slate-900" />
        <form class="anim-rise w-full max-w-sm" (ngSubmit)="submit()">
          <span class="icon-tile mb-5 !h-14 !w-14 text-2xl font-extrabold lg:!hidden">{{ appearance.systemName().charAt(0) }}</span>
          <h1 class="text-3xl font-extrabold">Welcome back</h1>
          <p class="mt-1 mb-8 muted">Sign in to {{ appearance.systemName() }}</p>
          <app-messages [state]="state" />
          <label class="label" for="identifier">Email or username</label>
          <input id="identifier" class="input mb-4 !py-3" type="text" name="identifier" [(ngModel)]="identifier" autocomplete="username" autocapitalize="none" spellcheck="false" required>
          <label class="label" for="password">Password</label>
          <div class="relative mb-6">
            <input id="password" class="input !py-3 !pr-12" [type]="reveal() ? 'text' : 'password'" name="password" [(ngModel)]="password" autocomplete="current-password" required>
            <button type="button" class="icon-btn absolute top-1 right-1" [attr.aria-label]="reveal() ? 'Hide password' : 'Show password'" [attr.aria-pressed]="reveal()" (click)="reveal.set(!reveal())"><app-icon name="eye" /></button>
          </div>
          <button class="btn w-full !py-3" [disabled]="state.busy()">{{ state.busy() ? 'Signing in…' : 'Sign in' }}</button>
          @if (signUp()) { <p class="mt-6 text-center text-sm">New here? <a class="link font-semibold underline" routerLink="/signup">Register your company</a></p> }
        </form>
      </section>
    </div>
  `,
})
export class LoginComponent {
  private auth = inject(AuthService);
  readonly appearance = inject(AppearanceService);
  private router = inject(Router);
  readonly state = new PageState();
  identifier = '';
  password = '';
  readonly reveal = signal(false);
  readonly features = [
    { icon: 'money', title: 'Accurate pay', text: 'Tax, levies and pension worked out and explained.' },
    { icon: 'shield', title: 'Checked before it is paid', text: 'One person prepares, another approves.' },
    { icon: 'users', title: 'Staff help themselves', text: 'Payslips, leave and requests on any screen.' },
  ];
  readonly signUp = signal(false);

  constructor() { inject(Api).get<{ enabled: boolean }>('signup').then(o => this.signUp.set(o.enabled)).catch(() => {}); }

  async submit(): Promise<void> {
    if (await this.state.run(() => this.auth.login(this.identifier, this.password))) await this.router.navigateByUrl('/');
  }
}
