import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { CompanyService } from '../core/company.service';
import { Company } from '../core/models';
import { SidebarComponent } from './sidebar.component';
import { TopbarComponent } from './topbar.component';

const NARROW_KEY = 'payroll.menu-narrow';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, SidebarComponent, TopbarComponent],
  template: `
    <div class="min-h-screen lg:flex">
      <app-sidebar [open]="menuOpen()" [narrowChoice]="narrow()" (closed)="menuOpen.set(false)" (narrowToggled)="toggleNarrow()" />
      <div class="min-w-0 flex-1">
        <app-topbar (menuToggled)="menuOpen.set(!menuOpen())" (companyChosen)="choose($event)" />
        <main class="mx-auto max-w-[96rem] p-4 pb-24 lg:p-8">
          @if (waiting()) { <div class="card max-w-md text-sm muted">Choose a company at the top of the page.</div> }
          <!-- rebuilt when the company changes, so no page keeps another company's data -->
          @for (key of [company.key()]; track key) {
            @if (auth.user() && !waiting()) { <router-outlet /> }
          }
        </main>
      </div>
    </div>
  `,
})
export class ShellComponent {
  readonly auth = inject(AuthService);
  readonly company = inject(CompanyService);
  private router = inject(Router);
  readonly menuOpen = signal(false);
  readonly narrow = signal(this.savedNarrow());
  private url = toSignal(this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(() => this.router.url), startWith(this.router.url)), { requireSync: true });

  /** An operator on a page that works inside one company, with none chosen yet. */
  readonly waiting = computed(() => {
    this.url();
    let route = this.router.routerState.snapshot.root;
    while (route.firstChild) route = route.firstChild;
    return route.data['company'] === true && !this.auth.user()?.clientId && !this.company.id();
  });

  constructor() {
    if (!this.auth.user()?.clientId && this.auth.can('clients.manage'))
      inject(Api).get<Company[]>('clients').then(c => this.company.list.set(c)).catch(() => {});
    // pick up permission or menu changes made since sign-in
    this.auth.reload().catch(() => {});
  }

  toggleNarrow(): void {
    this.narrow.update(n => !n);
    try { localStorage.setItem(NARROW_KEY, this.narrow() ? '1' : '0'); } catch { /* storage blocked */ }
  }

  /** Changing company leaves record pages: their ids belong to the company before. */
  async choose(id: string): Promise<void> {
    const parent = /^\/(employees|runs)\//.exec(this.router.url)?.[1];
    if (parent) await this.router.navigateByUrl('/' + parent);
    this.company.choose(id);
  }

  private savedNarrow(): boolean {
    try { return localStorage.getItem(NARROW_KEY) === '1'; } catch { return false; }
  }
}
