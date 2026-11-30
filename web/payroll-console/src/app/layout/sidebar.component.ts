import { Component, computed, inject, input, output, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { NavigationEnd, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { AppearanceService } from '../core/appearance.service';
import { AuthService } from '../core/auth.service';
import { CompanyService } from '../core/company.service';
import { MenuModule, MenuSection } from '../core/models';
import { IconComponent, ROUTE_ICONS } from '../shared/icon.component';

/** The menu is whatever the server says this user may see. It can be narrowed to icons only. */
@Component({
  selector: 'app-sidebar',
  imports: [RouterLink, RouterLinkActive, FormsModule, IconComponent],
  host: { class: 'contents' },
  template: `
    @if (open()) { <div class="fixed inset-0 z-30 bg-black/50 lg:hidden" (click)="closed.emit()" aria-hidden="true"></div> }
    <nav class="sidebar fixed inset-y-0 left-0 z-40 w-72 max-w-[85vw] flex-col transition-[width] duration-200 lg:sticky lg:top-0 lg:z-auto lg:flex lg:h-screen lg:shrink-0"
         [class]="narrow() ? 'lg:w-[4.5rem]' : 'lg:w-64'" [class.hidden]="!open()" [class.flex]="open()" aria-label="Main">
      <div class="flex items-center gap-3 px-3.5 pt-4 pb-2">
        <span class="side-badge flex h-11 w-11 shrink-0 items-center justify-center rounded-2xl text-xl font-extrabold shadow-lg">{{ appearance.systemName().charAt(0) }}</span>
        @if (!narrow()) {
          <div class="min-w-0 flex-1">
            <div class="truncate text-lg leading-tight font-bold">{{ appearance.systemName() }}</div>
            <div class="side-muted truncate text-xs">{{ auth.user()?.clientId ? company.name() : 'Platform operator' }}</div>
          </div>
          <button type="button" class="side-hover side-muted cursor-pointer rounded-lg p-2 lg:hidden" aria-label="Close menu" (click)="closed.emit()"><app-icon name="close" /></button>
        }
      </div>

      @if (!narrow()) {
        <div class="px-3 pt-2">
          <label class="side-field side-muted flex items-center gap-2 rounded-lg px-3 focus-within:ring-2 focus-within:ring-brand-400">
            <app-icon name="search" [size]="16" />
            <input class="w-full bg-transparent py-2 text-sm text-[var(--side-text)] outline-none placeholder:text-current" placeholder="Search menu"
                   aria-label="Search menu" [ngModel]="query()" (ngModelChange)="query.set($event)">
          </label>
        </div>
      }

      <div class="side-scroll min-h-0 flex-1 overflow-y-auto px-3 py-3">
        @for (section of sections(); track section.name) {
          <div class="mb-3">
            @if (narrow()) { <div class="side-line mx-2 mb-2 border-t"></div> }
            @else { <div class="side-muted px-2 pb-1 text-[11px] font-semibold tracking-wider uppercase">{{ section.name }}</div> }
            @for (module of section.modules; track module.name) {
              @if (narrow()) {
                @for (link of module.items; track link.id) {
                  <a class="side-hover mb-1 flex h-10 items-center justify-center rounded-lg" routerLinkActive="side-active" [routerLinkActiveOptions]="{ exact: link.route === '/me' }" [routerLink]="link.route"
                     [title]="link.name" [attr.aria-label]="link.name"><app-icon [name]="icon(link.route)" [size]="20" /></a>
                }
              } @else {
                <button type="button" class="side-hover flex w-full cursor-pointer items-center gap-3 rounded-lg px-2 py-2 text-left text-sm"
                        [attr.aria-expanded]="isOpen(section, module)" (click)="toggle(section, module)">
                  <app-icon [name]="module.icon" />
                  <span class="flex-1 font-medium">{{ module.name }}</span>
                  <app-icon name="chevron" [size]="14" class="transition-transform" [class.rotate-90]="isOpen(section, module)" />
                </button>
                @if (isOpen(section, module)) {
                  <div class="side-line mt-0.5 ml-4 space-y-0.5 border-l pl-2">
                    @for (link of module.items; track link.id) {
                      <a class="side-hover flex items-center gap-2.5 rounded-lg px-3 py-1.5 text-sm" routerLinkActive="side-active" [routerLinkActiveOptions]="{ exact: link.route === '/me' }" [routerLink]="link.route" (click)="closed.emit()">
                        <app-icon [name]="icon(link.route)" [size]="15" />{{ link.name }}
                      </a>
                    }
                  </div>
                }
              }
            }
          </div>
        } @empty { <p class="side-muted px-2 text-sm">{{ query() ? 'Nothing matches.' : 'No menu has been assigned to your role.' }}</p> }
      </div>

      @if (!narrow()) {
        <a routerLink="/profile" class="side-field side-hover mx-3 mb-3 flex items-center gap-3 rounded-2xl p-3" (click)="closed.emit()">
          <span class="side-badge avatar h-9 w-9">{{ initials() }}</span>
          <span class="min-w-0 flex-1"><span class="block truncate text-sm font-semibold">{{ auth.user()?.name }} {{ auth.user()?.surname }}</span><span class="side-muted block truncate text-xs">{{ auth.user()?.roles?.[0] }}</span></span>
        </a>
      }

      <button type="button" class="side-line side-hover side-muted hidden cursor-pointer items-center justify-center gap-2 border-t py-3 text-sm lg:flex"
              (click)="narrowToggled.emit()" [attr.aria-label]="narrow() ? 'Expand menu' : 'Collapse menu'" [attr.aria-pressed]="narrow()">
        <app-icon [name]="narrow() ? 'expand' : 'collapse'" />@if (!narrow()) { <span>Collapse menu</span> }
      </button>
    </nav>
  `,
})
export class SidebarComponent {
  readonly auth = inject(AuthService);
  readonly company = inject(CompanyService);
  readonly appearance = inject(AppearanceService);
  private router = inject(Router);
  /** Shown as a drawer on small screens. */
  readonly open = input(false);
  /** Icons only on wide screens. */
  readonly narrowChoice = input(false);
  readonly closed = output<void>();
  readonly narrowToggled = output<void>();
  readonly query = signal('');
  /** Modules opened or closed by hand; the others follow the current page. */
  private choices = signal<Record<string, boolean>>({});
  private url = toSignal(this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(() => this.router.url), startWith(this.router.url)), { requireSync: true });

  /** The drawer on a phone is always full width. */
  readonly narrow = computed(() => this.narrowChoice() && !this.open());

  readonly sections = computed<MenuSection[]>(() => {
    const menus = this.auth.user()?.menus ?? [];
    const q = this.narrow() ? '' : this.query().trim().toLowerCase();
    if (!q) return menus;
    return menus.map(s => ({
      ...s,
      modules: s.modules.map(m => m.name.toLowerCase().includes(q) ? m : { ...m, items: m.items.filter(i => i.name.toLowerCase().includes(q)) })
        .filter(m => m.items.length > 0),
    })).filter(s => s.modules.length > 0);
  });

  readonly initials = computed(() => `${this.auth.user()?.name?.[0] ?? ''}${this.auth.user()?.surname?.[0] ?? ''}`.toUpperCase());

  icon(route: string): string { return ROUTE_ICONS[route] ?? 'dot'; }

  isOpen(section: MenuSection, module: MenuModule): boolean {
    if (this.query()) return true;
    const path = this.url().split('?')[0];
    // self-service is all an employee has, so it starts open
    return this.choices()[`${section.name}/${module.name}`] ?? (section.name === 'My work' || module.items.some(i => path === i.route || path.startsWith(i.route + '/')));
  }

  toggle(section: MenuSection, module: MenuModule): void {
    const open = this.isOpen(section, module);
    this.choices.update(c => ({ ...c, [`${section.name}/${module.name}`]: !open }));
  }
}
