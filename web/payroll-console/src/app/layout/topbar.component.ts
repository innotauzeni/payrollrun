import { Component, ElementRef, HostListener, computed, inject, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { AuthService } from '../core/auth.service';
import { CompanyService } from '../core/company.service';
import { IconComponent } from '../shared/icon.component';
import { ThemeToggleComponent } from '../shared/theme-toggle.component';
import { QuickSearchComponent } from './quick-search.component';

@Component({
  selector: 'app-topbar',
  imports: [RouterLink, IconComponent, ThemeToggleComponent, QuickSearchComponent],
  host: { class: 'sticky top-0 z-20 block' },
  template: `
    <header class="topbar flex h-[4.5rem] items-center gap-2 border-b border-slate-200/70 bg-white/95 px-3 sm:gap-3 lg:px-8 dark:border-slate-800 dark:bg-slate-900/95">
      <button type="button" class="icon-btn lg:!hidden" aria-label="Menu" (click)="menuToggled.emit()"><app-icon name="menu" [size]="20" /></button>
      <nav class="min-w-0 flex-1" aria-label="Where you are">
        @if (place(); as p) {
          <p class="topbar-ink truncate text-xs muted">{{ p.section }} <span aria-hidden="true">/</span> {{ p.module }}</p>
          <p class="topbar-ink truncate font-semibold">{{ p.page }}</p>
        } @else { <p class="topbar-ink truncate font-semibold">{{ company.name() }}</p> }
      </nav>
      @if (!auth.user()?.clientId) {
        <select class="input w-36 sm:w-56" aria-label="Company" (change)="choose($event)">
          <option value="" [selected]="!company.id()">Choose a company</option>
          @for (c of company.list(); track c.id) { <option [value]="c.id" [selected]="company.id() === c.id">{{ c.name }}</option> }
        </select>
      }
      @if (auth.user()?.companies?.length) {
        <select class="input w-36 sm:w-56" aria-label="Working in" (change)="choose($event)">
          @for (c of auth.user()?.companies; track c.id) { <option [value]="c.id" [selected]="(company.working() || auth.user()?.clientId) === c.id">{{ c.name }}</option> }
        </select>
      }
      <app-quick-search />
      <app-theme-toggle />
      <div class="relative">
        <button type="button" class="flex cursor-pointer items-center gap-2 rounded-full border border-slate-200 p-1 hover:bg-slate-100 sm:pr-3 dark:border-slate-700 dark:hover:bg-slate-800"
                aria-haspopup="menu" aria-label="Your account" [attr.aria-expanded]="open()" (click)="open.set(!open())">
          <span class="avatar h-9 w-9 bg-linear-to-br from-brand-500 to-brand-800 text-white">{{ initials() }}</span>
          <span class="hidden max-w-40 text-left leading-tight sm:block">
            <span class="topbar-ink block truncate text-sm font-medium">{{ auth.user()?.name }} {{ auth.user()?.surname }}</span>
            <span class="topbar-ink block truncate text-xs muted">{{ auth.user()?.roles?.[0] }}</span>
          </span>
        </button>
        @if (open()) {
          <div role="menu" class="anim-pop absolute right-0 mt-2 w-64 overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-xl dark:border-slate-700 dark:bg-slate-900">
            <div class="border-b border-slate-100 p-4 dark:border-slate-800">
              <p class="truncate font-semibold">{{ auth.user()?.name }} {{ auth.user()?.surname }}</p>
              <p class="truncate text-xs muted">{{ auth.user()?.email }}</p>
              <p class="mt-2"><span class="badge badge-on">{{ auth.user()?.roles?.join(', ') }}</span></p>
            </div>
            <div class="p-2">
              <a role="menuitem" class="menu-item" routerLink="/profile" (click)="open.set(false)"><app-icon name="users" />My profile</a>
              <a role="menuitem" class="menu-item" routerLink="/change-password"><app-icon name="lock" />Change password</a>
              <button type="button" role="menuitem" class="menu-item !text-red-600" (click)="auth.logout()"><app-icon name="logout" />Sign out</button>
            </div>
          </div>
        }
      </div>
    </header>
  `,
})
export class TopbarComponent {
  readonly auth = inject(AuthService);
  readonly company = inject(CompanyService);
  private router = inject(Router);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  readonly menuToggled = output<void>();
  readonly companyChosen = output<string>();
  readonly open = signal(false);
  private url = toSignal(this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(() => this.router.url), startWith(this.router.url)), { requireSync: true });

  readonly initials = computed(() => `${this.auth.user()?.name?.[0] ?? ''}${this.auth.user()?.surname?.[0] ?? ''}`.toUpperCase());

  /** The menu entry for the current page. */
  readonly place = computed(() => {
    const path = this.url().split(/[?#]/)[0];
    if (path === '/profile') return { section: 'Account', module: this.auth.user()?.userName ?? '', page: 'My profile' };
    for (const section of this.auth.user()?.menus ?? [])
      for (const module of section.modules)
        for (const item of module.items)
          if (path === item.route || (item.route !== '/me' && path.startsWith(item.route + '/'))) return { section: section.name, module: module.name, page: item.name };
    return null;
  });

  choose(event: Event): void { this.companyChosen.emit((event.target as HTMLSelectElement).value); }

  @HostListener('document:click', ['$event.target'])
  clicked(target: EventTarget | null): void {
    if (this.open() && !this.host.nativeElement.firstElementChild?.querySelector('[aria-haspopup]')?.contains(target as Node)) this.open.set(false);
  }

  @HostListener('document:keydown.escape')
  escape(): void { this.open.set(false); }
}
