import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../core/api.service';
import { AppearanceService } from '../core/appearance.service';
import { AuthService } from '../core/auth.service';
import { price, SignUpOptions } from '../core/saas.models';
import { MessagesComponent } from '../shared/messages.component';
import { PageState } from '../shared/page';
import { ThemeToggleComponent } from '../shared/theme-toggle.component';

@Component({
  selector: 'app-signup',
  imports: [FormsModule, RouterLink, MessagesComponent, ThemeToggleComponent],
  template: `
    <div class="hero flex min-h-screen items-center justify-center p-4">
      <app-theme-toggle class="fixed top-4 right-4 rounded-lg bg-white shadow dark:bg-slate-900" />
      <div class="card anim-rise w-full max-w-2xl !rounded-3xl !p-6 shadow-2xl sm:!p-10">
        <h1 class="mb-1 text-2xl font-semibold">Start with {{ appearance.systemName() }}</h1>
        @if (options(); as o) {
          @if (!o.enabled) {
            <p class="my-4 text-sm muted">New companies cannot sign up here at the moment. Contact the platform operator.</p>
          } @else {
            <p class="mb-5 text-sm muted">{{ o.trialDays }} days free. No payment is needed to start.</p>
            <app-messages [state]="state" />
            <form class="grid gap-4 sm:grid-cols-2" (ngSubmit)="submit()">
              <fieldset class="sm:col-span-2"><legend class="label">Plan</legend>
                <div class="grid gap-3 sm:grid-cols-2">
                  @for (p of o.plans; track p.id) {
                    <label class="flex cursor-pointer gap-3 rounded-xl border border-slate-200 p-4 dark:border-slate-700" [class.picked]="form.planId === p.id">
                      <input type="radio" name="planId" [value]="p.id" [(ngModel)]="form.planId">
                      <span class="text-sm"><span class="block font-semibold">{{ p.name }}</span><span class="block">{{ price(p) }}</span>
                        <span class="block text-xs muted">{{ p.maxEmployees ? 'Up to ' + p.maxEmployees + ' employees' : 'Any number of employees' }}{{ p.description ? ' · ' + p.description : '' }}</span></span>
                    </label>
                  }
                </div>
              </fieldset>
              <label class="sm:col-span-2"><span class="label">Company name</span><input class="input" name="companyName" [(ngModel)]="form.companyName" maxlength="200" required></label>
              <label><span class="label">Your first name</span><input class="input" name="name" [(ngModel)]="form.name" maxlength="100" autocomplete="given-name" required></label>
              <label><span class="label">Surname</span><input class="input" name="surname" [(ngModel)]="form.surname" maxlength="100" autocomplete="family-name" required></label>
              <label><span class="label">Email</span><input class="input" type="email" name="email" [(ngModel)]="form.email" maxlength="256" autocomplete="email" required></label>
              <label><span class="label">Phone (optional)</span><input class="input" name="phone" [(ngModel)]="form.phone" maxlength="50" autocomplete="tel"></label>
              <label><span class="label">Password</span><input class="input" type="password" name="password" [(ngModel)]="form.password" autocomplete="new-password" required></label>
              <label><span class="label">Password again</span><input class="input" type="password" name="repeat" [(ngModel)]="repeat" autocomplete="new-password" required></label>
              <p class="text-xs muted sm:col-span-2">At least 10 characters, with upper and lower case letters, a digit and a symbol.</p>
              @if (repeat && repeat !== form.password) { <p class="error sm:col-span-2">The two passwords differ.</p> }
              <button class="btn sm:col-span-2" [disabled]="state.busy() || !complete()">Create my company</button>
            </form>
          }
        } @else { <app-messages [state]="state" /> }
        <p class="mt-4 text-center text-sm"><a class="text-brand-700 underline dark:text-brand-300" routerLink="/login">I already have an account</a></p>
      </div>
    </div>
  `,
})
export class SignUpComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  private router = inject(Router);
  readonly appearance = inject(AppearanceService);
  readonly state = new PageState();
  readonly options = signal<SignUpOptions | null>(null);
  readonly price = price;
  form = { companyName: '', name: '', surname: '', email: '', phone: '', password: '', planId: '' };
  repeat = '';

  constructor() {
    void this.state.run(async () => {
      const options = await this.api.get<SignUpOptions>('signup');
      this.form.planId = options.plans[0]?.id ?? '';
      this.options.set(options);
    });
  }

  complete(): boolean {
    const f = this.form;
    return !!(f.planId && f.companyName.trim() && f.name.trim() && f.surname.trim() && f.email.trim() && f.password && f.password === this.repeat);
  }

  async submit(): Promise<void> {
    if (!this.complete()) return;
    const ok = await this.state.run(async () => {
      await this.api.post('signup', { ...this.form, phone: this.form.phone || null });
      await this.auth.login(this.form.email, this.form.password);
    });
    if (ok) await this.router.navigateByUrl('/');
  }
}
