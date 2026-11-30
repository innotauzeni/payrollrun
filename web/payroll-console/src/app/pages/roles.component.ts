import { Component, computed, inject, signal, WritableSignal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { Catalogue, Role, RoleAccess } from '../core/models';
import { IconComponent, ROUTE_ICONS } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';

interface Item { id: number; name: string; hint: string; icon: string }
interface Group { name: string; items: Item[] }

/** "ClientAdmin" reads as "Client Admin". */
const spaced = (name: string) => name.replace(/([a-z])([A-Z])/g, '$1 $2');
const same = (a: Set<number>, b: number[]) => a.size === b.length && b.every(x => a.has(x));
import { DialogService } from '../shared/dialog.component';

@Component({
  selector: 'app-roles',
  imports: [FormsModule, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Roles and menus" icon="shield" subtitle="Choose what each role may do and which menus it sees">
      <button type="button" class="btn" (click)="adding.set(!adding())"><app-icon name="plus" [size]="16" />New role</button>
    </app-page-header>
    <app-messages [state]="state" />

    @if (adding()) {
      <form class="card mb-5 grid gap-3 sm:grid-cols-[1fr_2fr_auto_auto] sm:items-end" (ngSubmit)="create()">
        <label><span class="label">Role name</span><input class="input" name="newName" [(ngModel)]="newName" maxlength="100" placeholder="For example HR Officer" required></label>
        <label><span class="label">Description</span><input class="input" name="newDescription" [(ngModel)]="newDescription" maxlength="300" placeholder="What the role is for"></label>
        <button class="btn" [disabled]="state.busy() || !newName.trim()">Create role</button>
        <button type="button" class="btn-light" (click)="adding.set(false)">Cancel</button>
      </form>
    }

    <div class="grid items-start gap-5 lg:grid-cols-[19rem_1fr]">
      <aside class="card !p-2" aria-label="Roles">
        <p class="px-3 pt-2 pb-1 text-[11px] font-semibold tracking-wider uppercase muted">Roles · {{ roles().length }}</p>
        @for (r of roles(); track r.id) {
          <button type="button" class="flex w-full cursor-pointer items-center gap-3 rounded-xl border border-transparent px-3 py-2.5 text-left transition hover:bg-slate-100 dark:hover:bg-slate-800"
                  [class.picked]="access()?.role?.id === r.id" [class.!border-brand-500]="access()?.role?.id === r.id" [attr.aria-pressed]="access()?.role?.id === r.id" (click)="open(r)">
            <span class="flex h-10 w-10 shrink-0 items-center justify-center rounded-lg text-sm font-semibold" [class]="tone(r)">{{ initials(r) }}</span>
            <span class="min-w-0 flex-1">
              <span class="block truncate text-sm font-semibold">{{ title(r) }}</span>
              <span class="block truncate text-xs muted">{{ r.description || 'Custom role' }}</span>
            </span>
            <app-icon name="chevron" [size]="14" class="muted" />
          </button>
        }
      </aside>

      @if (access(); as a) {
        <div class="min-w-0 space-y-5">
          <div class="card flex flex-wrap items-center gap-4">
            <span class="flex h-14 w-14 items-center justify-center rounded-2xl text-lg font-semibold" [class]="tone(a.role)">{{ initials(a.role) }}</span>
            <div class="min-w-0 flex-1">
              <div class="flex flex-wrap items-center gap-2">
                <h2 class="text-lg font-semibold">{{ title(a.role) }}</h2>
                <span class="badge" [class.badge-info]="a.role.level === 'platform'" [class.badge-on]="a.role.level !== 'platform'">{{ a.role.level === 'platform' ? 'Platform' : 'Company' }}</span>
                <span class="badge badge-off">{{ a.role.isSystem ? 'Built in' : 'Custom' }}</span>
              </div>
              <p class="text-sm muted">{{ a.role.description }}</p>
              <p class="mt-1 text-xs muted">{{ chosenPermissions() }} of {{ permissionTotal() }} permissions · {{ menuIds().size }} of {{ menuTotal() }} menus</p>
            </div>
            <div class="flex flex-wrap items-center gap-2">
              @if (!a.role.isSystem) { <button type="button" class="btn-light !text-red-600" (click)="remove(a.role)">Delete</button> }
              @if (!locked()) {
                @if (changed()) {
                  <span class="badge badge-warn">Unsaved changes</span>
                  <button type="button" class="btn-light" (click)="show(a)">Discard</button>
                }
                <button type="button" class="btn" [disabled]="state.busy() || !changed()" (click)="save()"><app-icon name="check" [size]="16" />Save changes</button>
              }
            </div>
          </div>

          @if (locked()) {
            <p class="warn flex items-center gap-2"><app-icon name="lock" />The platform role always has full access and cannot be changed.</p>
          }

          <div class="flex flex-wrap items-center gap-2">
            <button type="button" [class.btn]="tab() === 'permissions'" [class.btn-light]="tab() !== 'permissions'" (click)="tab.set('permissions')"><app-icon name="shield" [size]="16" />Permissions</button>
            <button type="button" [class.btn]="tab() === 'menus'" [class.btn-light]="tab() !== 'menus'" (click)="tab.set('menus')"><app-icon name="menu" [size]="16" />Menus</button>
            <label class="relative ml-auto w-full sm:w-72">
              <span class="pointer-events-none absolute top-2.5 left-3 muted"><app-icon name="search" [size]="16" /></span>
              <input class="input !pl-9" name="search" placeholder="Search" aria-label="Search" [ngModel]="search()" (ngModelChange)="search.set($event)">
            </label>
          </div>

          <div class="grid gap-4 xl:grid-cols-2">
            @for (g of groups(); track g.name) {
              <section class="card !p-0">
                <header class="flex items-center justify-between gap-3 border-b border-slate-100 px-4 py-3 dark:border-slate-800">
                  <div><h3 class="font-semibold">{{ g.name }}</h3><p class="text-xs muted">{{ count(g) }} of {{ g.items.length }} on</p></div>
                  <label class="flex items-center gap-2 text-xs muted">All
                    <input type="checkbox" class="switch" [attr.aria-label]="'All of ' + g.name" [checked]="count(g) === g.items.length" [disabled]="locked()" (change)="setAll(g, $any($event.target).checked)">
                  </label>
                </header>
                <ul class="p-2">
                  @for (i of g.items; track i.id) {
                    <li>
                      <label class="flex items-center gap-3 rounded-lg px-2 py-2 hover:bg-slate-50 dark:hover:bg-slate-800/60" [class.cursor-pointer]="!locked()">
                        <span class="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg"
                              [class]="selected().has(i.id) ? 'bg-brand-100 text-brand-700 dark:bg-brand-900/60 dark:text-brand-200' : 'bg-slate-100 text-slate-400 dark:bg-slate-800'">
                          <app-icon [name]="i.icon" [size]="16" />
                        </span>
                        <span class="min-w-0 flex-1"><span class="block text-sm font-medium">{{ i.name }}</span><span class="block truncate text-xs muted">{{ i.hint }}</span></span>
                        <input type="checkbox" class="switch" [checked]="selected().has(i.id)" [disabled]="locked()" (change)="flip(i.id)">
                      </label>
                    </li>
                  }
                </ul>
              </section>
            } @empty { <p class="card text-sm muted">Nothing matches your search.</p> }
          </div>
        </div>
      } @else { <div class="card py-16 text-center text-sm muted">{{ state.busy() ? 'Loading…' : 'Choose a role to see its access.' }}</div> }
    </div>
  `,
})
export class RolesComponent {
  private dialog = inject(DialogService);
  private api = inject(Api);
  readonly state = new PageState();
  readonly roles = signal<Role[]>([]);
  readonly catalogue = signal<Catalogue | null>(null);
  readonly access = signal<RoleAccess | null>(null);
  readonly permissionIds = signal(new Set<number>());
  readonly menuIds = signal(new Set<number>());
  readonly tab = signal<'permissions' | 'menus'>('permissions');
  readonly search = signal('');
  readonly adding = signal(false);
  newName = '';
  newDescription = '';

  readonly locked = computed(() => this.access()?.role.level === 'platform');
  readonly title = (r: Role) => spaced(r.name);
  readonly initials = (r: Role) => spaced(r.name).split(/\s+/).slice(0, 2).map(w => w[0]?.toUpperCase() ?? '').join('');

  /** Permissions reserved for the platform operator are listed only on the platform role. */
  private permissions = computed(() => (this.catalogue()?.permissions ?? []).filter(p => this.locked() || (p.module !== 'Platform')));
  readonly permissionTotal = computed(() => this.permissions().length);
  readonly chosenPermissions = computed(() => this.permissions().filter(p => this.permissionIds().has(p.id)).length);
  private menus = computed<Group[]>(() => (this.catalogue()?.menus ?? []).map(s => ({
    name: s.name,
    items: s.modules.flatMap(m => m.items.map(i => ({ id: i.id, name: i.name, hint: m.name, icon: ROUTE_ICONS[i.route] ?? 'dot' }))),
  })));
  readonly menuTotal = computed(() => this.menus().reduce((n, g) => n + g.items.length, 0));

  readonly selected = computed(() => this.tab() === 'permissions' ? this.permissionIds() : this.menuIds());

  /** The cards of the open tab, narrowed by the search. */
  readonly groups = computed<Group[]>(() => {
    const all: Group[] = this.tab() === 'menus' ? this.menus()
      : [...new Set(this.permissions().map(p => p.module))].map(module => ({
          name: module,
          items: this.permissions().filter(p => p.module === module).map(p => ({ id: p.id, name: p.displayName, hint: p.name, icon: p.name.endsWith('.view') ? 'search' : 'check' })),
        }));
    const q = this.search().trim().toLowerCase();
    if (!q) return all;
    return all.map(g => g.name.toLowerCase().includes(q) ? g : { ...g, items: g.items.filter(i => `${i.name} ${i.hint}`.toLowerCase().includes(q)) })
      .filter(g => g.items.length > 0);
  });

  readonly changed = computed(() => {
    const a = this.access();
    return !!a && (!same(this.permissionIds(), a.permissionIds) || !same(this.menuIds(), a.submoduleIds));
  });

  constructor() {
    void this.state.run(async () => {
      this.catalogue.set(await this.api.get<Catalogue>('roles/catalogue'));
      await this.load();
      const first = this.roles().find(r => r.level !== 'platform') ?? this.roles()[0];
      if (first) this.show(await this.api.get<RoleAccess>(`roles/${first.id}`));
    });
  }

  tone(r: Role): string {
    return r.level === 'platform' ? 'bg-sky-100 text-sky-700 dark:bg-sky-900/50 dark:text-sky-200'
      : r.isSystem ? 'bg-brand-100 text-brand-700 dark:bg-brand-900/60 dark:text-brand-200'
      : 'bg-amber-100 text-amber-700 dark:bg-amber-900/50 dark:text-amber-200';
  }

  count(g: Group): number { return g.items.filter(i => this.selected().has(i.id)).length; }

  flip(id: number): void { this.change(next => { if (!next.delete(id)) next.add(id); }); }

  setAll(g: Group, on: boolean): void { this.change(next => g.items.forEach(i => on ? next.add(i.id) : next.delete(i.id))); }

  async open(role: Role): Promise<void> {
    if (role.id === this.access()?.role.id) return;
    if (this.changed() && !await this.dialog.confirm('Discard your unsaved changes?')) return;
    await this.state.run(async () => this.show(await this.api.get<RoleAccess>(`roles/${role.id}`)));
  }

  show(a: RoleAccess): void {
    this.access.set(a);
    this.permissionIds.set(new Set(a.permissionIds));
    this.menuIds.set(new Set(a.submoduleIds));
  }

  async create(): Promise<void> {
    if (this.changed() && !await this.dialog.confirm('Discard your unsaved changes?')) return;
    await this.state.run(async () => {
      const role = await this.api.post<Role>('roles', { name: this.newName, description: this.newDescription });
      this.newName = '';
      this.newDescription = '';
      this.adding.set(false);
      await this.load();
      this.show(await this.api.get<RoleAccess>(`roles/${role.id}`));
    }, 'Role created. Switch on what it may do, then save.');
  }

  async save(): Promise<void> {
    const id = this.access()!.role.id;
    const body = { permissionIds: [...this.permissionIds()], submoduleIds: [...this.menuIds()] };
    await this.state.run(async () => this.show(await this.api.put<RoleAccess>(`roles/${id}/access`, body)), 'Access saved.');
  }

  async remove(role: Role): Promise<void> {
    if (!await this.dialog.confirm(`Delete the role ${role.name}?`)) return;
    await this.state.run(async () => {
      await this.api.delete(`roles/${role.id}`);
      this.access.set(null);
      await this.load();
    }, 'Role deleted.');
  }

  private change(edit: (next: Set<number>) => void): void {
    if (this.locked()) return;
    const target: WritableSignal<Set<number>> = this.tab() === 'permissions' ? this.permissionIds : this.menuIds;
    const next = new Set(target());
    edit(next);
    target.set(next);
  }

  private async load(): Promise<void> { this.roles.set(await this.api.get<Role[]>('roles')); }
}
