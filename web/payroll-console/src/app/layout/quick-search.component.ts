import { Component, computed, ElementRef, HostListener, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { IconComponent, ROUTE_ICONS } from '../shared/icon.component';

@Component({
  selector: 'app-quick-search',
  imports: [FormsModule, IconComponent],
  template: `
    <button type="button" class="hidden w-56 cursor-pointer items-center gap-2 rounded-xl border border-slate-200 bg-white/70 px-3 py-2 text-sm text-slate-400 transition hover:border-brand-300 md:flex dark:border-slate-700 dark:bg-slate-800/60" (click)="show()">
      <app-icon name="search" [size]="16" /><span class="flex-1 text-left">Go to…</span><kbd class="rounded-md border border-slate-200 px-1.5 text-[11px] font-semibold dark:border-slate-600">Ctrl K</kbd>
    </button>
    <button type="button" class="icon-btn md:!hidden" aria-label="Search pages" (click)="show()"><app-icon name="search" [size]="20" /></button>
    @if (open()) {
      <div class="anim-fade fixed inset-0 z-[75] flex items-start justify-center bg-slate-950/50 p-4 pt-[12vh] backdrop-blur-sm" (click)="open.set(false)">
        <div class="anim-pop w-full max-w-lg overflow-hidden rounded-3xl bg-white text-slate-700 shadow-2xl dark:bg-slate-900 dark:text-slate-200" role="dialog" aria-label="Go to a page" (click)="$event.stopPropagation()">
          <label class="flex items-center gap-3 border-b border-slate-100 px-5 dark:border-slate-800"><app-icon name="search" />
            <input #box class="w-full bg-transparent py-4 outline-none" name="quick" placeholder="Where to?" autocomplete="off" [ngModel]="query()" (ngModelChange)="query.set($event); at.set(0)" (keydown)="key($event)"></label>
          <ul class="max-h-80 overflow-y-auto p-2">
            @for (p of found(); track p.route; let i = $index) {
              <li><button type="button" class="menu-item" [class.picked]="i === at()" (click)="go(p.route)" (mouseenter)="at.set(i)">
                <app-icon [name]="p.icon" /><span class="flex-1 font-medium">{{ p.name }}</span><span class="text-xs muted">{{ p.module }}</span></button></li>
            } @empty { <li class="px-4 py-8 text-center text-sm muted">No page matches.</li> }
          </ul>
        </div>
      </div>
    }
  `,
})
export class QuickSearchComponent {
  private auth = inject(AuthService);
  private router = inject(Router);
  private box = viewChild<ElementRef<HTMLInputElement>>('box');
  readonly open = signal(false);
  readonly query = signal('');
  readonly at = signal(0);

  private readonly pages = computed(() => (this.auth.user()?.menus ?? []).flatMap(s => s.modules.flatMap(m =>
    m.items.map(i => ({ name: i.name, route: i.route, module: m.name, icon: ROUTE_ICONS[i.route] ?? 'dot' })))));
  readonly found = computed(() => {
    const q = this.query().trim().toLowerCase();
    return this.pages().filter(p => !q || (p.name + ' ' + p.module).toLowerCase().includes(q));
  });

  show(): void {
    this.query.set('');
    this.at.set(0);
    this.open.set(true);
    setTimeout(() => this.box()?.nativeElement.focus());
  }

  key(event: KeyboardEvent): void {
    const count = this.found().length;
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (count) this.at.set((this.at() + (event.key === 'ArrowDown' ? 1 : count - 1)) % count);
    } else if (event.key === 'Enter') { const page = this.found()[this.at()]; if (page) this.go(page.route); }
  }

  go(route: string): void {
    this.open.set(false);
    void this.router.navigateByUrl(route);
  }

  @HostListener('document:keydown', ['$event'])
  shortcut(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') { event.preventDefault(); this.show(); }
    else if (event.key === 'Escape') this.open.set(false);
  }
}
