import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DialogService } from './dialog.component';
import { DrawerComponent } from './drawer.component';
import { IconComponent } from './icon.component';
import { MessagesComponent } from './messages.component';
import { PageState } from './page';

export type Model = Record<string, any>;
export interface Option { value: string; label: string }
export interface Tag { text: string; tone: 'badge-on' | 'badge-off' | 'badge-warn' | 'badge-info' | 'badge-bad' }

export interface Field {
  key: string; label: string;
  type?: 'text' | 'email' | 'password' | 'number' | 'textarea' | 'select' | 'checkbox' | 'multi' | 'date' | 'time';
  options?: (model: Model) => Option[];
  required?: boolean; max?: number; wide?: boolean; hint?: string;
  show?: (model: Model, editing: boolean) => boolean;
  locked?: (model: Model, editing: boolean) => boolean;
}
export interface Column<T> { label: string; value: (row: T) => string }
export interface RowAction<T> { label: string; icon: string; show?: (row: T) => boolean; run: (row: T) => void | Promise<void> }

/** Everything that makes one list different from another. */
export interface Resource<T> {
  singular: string;
  load: () => Promise<T[]>;
  id: (row: T) => string;
  title: (row: T) => string;
  subtitle?: (row: T) => string;
  tags?: (row: T) => Tag[];
  columns: Column<T>[];
  /** Label and value pairs of the details panel. */
  details: (row: T) => [string, string][];
  /** Absent when the list has no Active/Inactive state. */
  active?: (row: T) => boolean;
  fields?: Field[];
  model?: (row: T | null) => Model;
  save?: (model: Model, row: T | null) => Promise<unknown>;
  remove?: (row: T) => Promise<unknown>;
  canCreate?: boolean;
  canEdit?: (row: T) => boolean;
  canDelete?: (row: T) => boolean;
  actions?: RowAction<T>[];
}

const PAGE = 20;
const TINTS = [
  'bg-brand-100 text-brand-800 dark:bg-brand-900/70 dark:text-brand-200', 'bg-sky-100 text-sky-800 dark:bg-sky-900/70 dark:text-sky-200',
  'bg-violet-100 text-violet-800 dark:bg-violet-900/70 dark:text-violet-200', 'bg-amber-100 text-amber-800 dark:bg-amber-900/60 dark:text-amber-200',
  'bg-rose-100 text-rose-800 dark:bg-rose-900/60 dark:text-rose-200', 'bg-emerald-100 text-emerald-800 dark:bg-emerald-900/60 dark:text-emerald-200',
];

/** A searchable list with view, edit and delete. A table on wide screens, cards on phones. */
@Component({
  selector: 'app-resource-list',
  imports: [FormsModule, NgTemplateOutlet, DrawerComponent, IconComponent, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <div class="card anim-rise overflow-hidden !p-0">
      <div class="flex flex-wrap items-center gap-3 border-b border-slate-100 p-4 dark:border-slate-800">
        <label class="relative w-full sm:w-72">
          <span class="pointer-events-none absolute top-3 left-3.5 muted"><app-icon name="search" [size]="16" /></span>
          <input class="input !pl-10" name="list-search" placeholder="Search" [attr.aria-label]="'Search ' + config().singular"
                 [ngModel]="query()" (ngModelChange)="query.set($event); page.set(1)">
        </label>
        @if (config().active) {
          <div class="panel flex rounded-xl p-1" role="group" aria-label="Status">
            @for (s of statuses; track s) {
              <button type="button" class="cursor-pointer rounded-lg px-3 py-1.5 text-xs font-semibold transition" [class]="status() === s ? 'bg-white text-brand-700 shadow-sm dark:bg-slate-700 dark:text-brand-200' : 'muted hover:text-brand-700'" (click)="status.set(s); page.set(1)">{{ s }}</button>
            }
          </div>
        }
        <span class="ml-auto text-sm muted">{{ filtered().length }} {{ filtered().length === 1 ? 'record' : 'records' }}</span>
        @if (config().canCreate) { <button type="button" class="btn w-full sm:w-auto" (click)="edit(null)"><app-icon name="plus" [size]="16" />New {{ config().singular }}</button> }
      </div>

      <div class="hidden overflow-x-auto md:block">
        <table class="table">
          <thead><tr><th>{{ config().singular }}</th>@for (c of config().columns; track c.label) { <th>{{ c.label }}</th> }<th class="text-right">Actions</th></tr></thead>
          <tbody>
            @for (row of shown(); track config().id(row)) {
              <tr>
                <td>
                  <button type="button" class="flex cursor-pointer items-center gap-3 text-left" (click)="viewing.set(row)">
                    <span class="avatar h-10 w-10" [class]="tint(row)">{{ initials(row) }}</span>
                    <span class="min-w-0"><span class="block font-semibold hover:underline">{{ config().title(row) }}</span><span class="block text-xs muted">{{ config().subtitle?.(row) }}</span></span>
                  </button>
                </td>
                @for (c of config().columns; track c.label) { <td>{{ c.value(row) }}</td> }
                <td><div class="flex justify-end gap-1"><ng-container *ngTemplateOutlet="buttons; context: { row: row }" /></div></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <ul class="divide-y divide-slate-100 md:hidden dark:divide-slate-800">
        @for (row of shown(); track config().id(row)) {
          <li class="p-4">
            <button type="button" class="flex w-full cursor-pointer items-center gap-3 text-left" (click)="viewing.set(row)">
              <span class="avatar h-11 w-11" [class]="tint(row)">{{ initials(row) }}</span>
              <span class="min-w-0 flex-1"><span class="block truncate font-semibold">{{ config().title(row) }}</span><span class="block truncate text-xs muted">{{ config().subtitle?.(row) }}</span></span>
              @for (t of config().tags?.(row); track t.text) { <span class="badge" [class]="t.tone">{{ t.text }}</span> }
            </button>
            <dl class="mt-2 grid grid-cols-2 gap-x-4 gap-y-1 text-sm">
              @for (c of config().columns; track c.label) { @if (c.label !== 'Status' && c.value(row)) { <div class="min-w-0"><dt class="text-[11px] uppercase muted">{{ c.label }}</dt><dd class="truncate">{{ c.value(row) }}</dd></div> } }
            </dl>
            <div class="mt-2 flex justify-end gap-1"><ng-container *ngTemplateOutlet="buttons; context: { row: row }" /></div>
          </li>
        }
      </ul>

      @if (!shown().length) {
        @if (state.busy()) {
          <div class="space-y-4 p-5" aria-label="Loading">
            @for (i of [1, 2, 3, 4]; track i) { <div class="flex items-center gap-3"><span class="skeleton h-10 w-10 !rounded-full"></span><span class="flex-1 space-y-2"><span class="skeleton h-3 w-1/3"></span><span class="skeleton h-3 w-1/5"></span></span><span class="skeleton hidden h-3 w-24 sm:block"></span></div> }
          </div>
        } @else {
          <div class="flex flex-col items-center gap-3 px-4 py-16 text-center">
            <span class="icon-tile !h-14 !w-14 opacity-90"><app-icon name="search" [size]="24" /></span>
            <p class="font-semibold">{{ query() || status() !== 'All' ? 'Nothing matches.' : 'Nothing here yet.' }}</p>
            <p class="max-w-xs text-sm muted">{{ query() || status() !== 'All' ? 'Try another word or clear the filter.' : config().canCreate ? 'Use the button above to add the first one.' : 'Records appear here as they are made.' }}</p>
          </div>
        }
      }
      @if (pages() > 1) {
        <div class="flex items-center justify-between border-t border-slate-200 p-3 text-sm muted dark:border-slate-800">
          <span>Page {{ current() }} of {{ pages() }}</span>
          <div class="flex gap-2">
            <button type="button" class="btn-light" [disabled]="current() <= 1" (click)="page.set(current() - 1)">Previous</button>
            <button type="button" class="btn-light" [disabled]="current() >= pages()" (click)="page.set(current() + 1)">Next</button>
          </div>
        </div>
      }
    </div>

    <ng-template #buttons let-row="row">
      <button type="button" class="icon-btn" title="View details" [attr.aria-label]="'View ' + config().title(row)" (click)="viewing.set(row)"><app-icon name="eye" /></button>
      @for (a of config().actions; track a.label) {
        @if (a.show?.(row) ?? true) { <button type="button" class="icon-btn" [title]="a.label" [attr.aria-label]="a.label + ' ' + config().title(row)" (click)="a.run(row)"><app-icon [name]="a.icon" /></button> }
      }
      @if (editable(row)) { <button type="button" class="icon-btn" title="Edit" [attr.aria-label]="'Edit ' + config().title(row)" (click)="edit(row)"><app-icon name="edit" /></button> }
      @if (deletable(row)) { <button type="button" class="icon-btn hover:!bg-red-50 hover:!text-red-600 dark:hover:!bg-red-950" title="Delete" [attr.aria-label]="'Delete ' + config().title(row)" (click)="remove(row)"><app-icon name="trash" /></button> }
    </ng-template>

    @if (viewing(); as row) {
      <app-drawer [heading]="config().title(row)" [subtitle]="config().subtitle?.(row) ?? ''" (closed)="viewing.set(null)">
        <div class="mb-4 flex flex-wrap gap-2">@for (t of config().tags?.(row); track t.text) { <span class="badge" [class]="t.tone">{{ t.text }}</span> }</div>
        <dl class="divide-y divide-slate-100 rounded-xl border border-slate-200 dark:divide-slate-800 dark:border-slate-800">
          @for (d of config().details(row); track d[0]) {
            <div class="grid gap-1 px-4 py-3 sm:grid-cols-[11rem_1fr]"><dt class="text-sm muted">{{ d[0] }}</dt><dd class="text-sm font-medium break-words">{{ d[1] || '—' }}</dd></div>
          }
        </dl>
        <ng-container footer>
          @for (a of config().actions; track a.label) { @if (a.show?.(row) ?? true) { <button footer type="button" class="btn-light" (click)="viewing.set(null); a.run(row)"><app-icon [name]="a.icon" [size]="16" />{{ a.label }}</button> } }
        </ng-container>
        @if (deletable(row)) { <button footer type="button" class="btn-light mr-auto !text-red-600" (click)="remove(row)"><app-icon name="trash" [size]="16" />Delete</button> }
        <button footer type="button" class="btn-light" (click)="viewing.set(null)">Close</button>
        @if (editable(row)) { <button footer type="button" class="btn" (click)="edit(row)"><app-icon name="edit" [size]="16" />Edit</button> }
      </app-drawer>
    }

    @if (form(); as f) {
      <app-drawer [heading]="(f.row ? 'Edit ' : 'New ') + config().singular" [subtitle]="f.row ? config().title(f.row) : ''" (closed)="form.set(null)">
        @if (formError()) { <p class="error mb-4" role="alert">{{ formError() }}</p> }
        <form id="resource-form" class="grid gap-4 sm:grid-cols-2" (ngSubmit)="save()">
          @for (field of config().fields; track field.key) {
            @if (field.show?.(f.model, !!f.row) ?? true) {
              @let off = field.locked?.(f.model, !!f.row) ?? false;
              @switch (field.type) {
                @case ('checkbox') {
                  <label class="flex items-center gap-3 text-sm" [class.sm:col-span-2]="field.wide">
                    <input type="checkbox" class="switch" [name]="field.key" [attr.name]="field.key" [(ngModel)]="f.model[field.key]" [disabled]="off">
                    <span><span class="font-medium">{{ field.label }}</span>@if (field.hint) { <span class="block text-xs muted">{{ field.hint }}</span> }</span>
                  </label>
                }
                @case ('multi') {
                  <fieldset class="sm:col-span-2"><legend class="label">{{ field.label }}</legend>
                    <div class="grid gap-2 sm:grid-cols-2">
                      @for (o of field.options!(f.model); track o.value) {
                        <label class="flex cursor-pointer items-center gap-3 rounded-lg border border-slate-200 px-3 py-2 text-sm dark:border-slate-700" [class.picked]="f.model[field.key].includes(o.value)">
                          <input type="checkbox" class="switch" [checked]="f.model[field.key].includes(o.value)" (change)="toggle(f.model, field.key, o.value)">{{ o.label }}
                        </label>
                      }
                    </div>
                  </fieldset>
                }
                @default {
                  <label [class.sm:col-span-2]="field.wide">
                    <span class="label">{{ field.label }}@if (field.required) { <span class="text-red-600"> *</span> }</span>
                    @switch (field.type) {
                      @case ('select') {
                        <select class="input" [attr.name]="field.key" [name]="field.key" [(ngModel)]="f.model[field.key]" (ngModelChange)="changed()" [disabled]="off">
                          @for (o of field.options!(f.model); track o.value) { <option [value]="o.value">{{ o.label }}</option> }
                        </select>
                      }
                      @case ('textarea') { <textarea class="input" rows="3" [attr.name]="field.key" [name]="field.key" [(ngModel)]="f.model[field.key]" [attr.maxlength]="field.max" [disabled]="off"></textarea> }
                      @default {
                        <input class="input" [type]="field.type ?? 'text'" [attr.name]="field.key" [name]="field.key" [(ngModel)]="f.model[field.key]" [attr.maxlength]="field.max"
                               [attr.autocomplete]="field.type === 'password' ? 'new-password' : 'off'" [disabled]="off">
                      }
                    }
                    @if (field.hint) { <span class="mt-1 block text-xs muted">{{ field.hint }}</span> }
                  </label>
                }
              }
            }
          }
        </form>
        <button footer type="button" class="btn-light" (click)="form.set(null)">Cancel</button>
        <button footer type="submit" form="resource-form" class="btn" [disabled]="state.busy() || !complete()"><app-icon name="check" [size]="16" />Save</button>
      </app-drawer>
    }
  `,
})
export class ResourceListComponent<T> implements OnInit {
  private dialog = inject(DialogService);
  readonly config = input.required<Resource<T>>();
  readonly state = new PageState();
  readonly rows = signal<T[]>([]);
  readonly query = signal('');
  readonly status = signal<'All' | 'Active' | 'Inactive'>('All');
  readonly page = signal(1);
  readonly viewing = signal<T | null>(null);
  readonly form = signal<{ row: T | null; model: Model } | null>(null);
  readonly formError = signal('');
  readonly statuses = ['All', 'Active', 'Inactive'] as const;

  readonly filtered = computed(() => {
    const config = this.config();
    const q = this.query().trim().toLowerCase();
    const status = this.status();
    return this.rows().filter(r => (status === 'All' || !config.active || config.active(r) === (status === 'Active'))
      && (!q || [config.title(r), config.subtitle?.(r) ?? '', ...config.columns.map(c => c.value(r))].join(' ').toLowerCase().includes(q)));
  });
  readonly pages = computed(() => Math.max(1, Math.ceil(this.filtered().length / PAGE)));
  readonly current = computed(() => Math.min(this.page(), this.pages()));
  readonly shown = computed(() => this.filtered().slice((this.current() - 1) * PAGE, this.current() * PAGE));

  ngOnInit(): void { void this.reload(); }

  async reload(): Promise<void> { await this.state.run(async () => this.rows.set(await this.config().load())); }

  /** The same record always gets the same colour. */
  tint(row: T): string {
    let hash = 0;
    for (const c of this.config().title(row)) hash = (hash * 31 + c.charCodeAt(0)) >>> 0;
    return TINTS[hash % TINTS.length];
  }

  initials(row: T): string {
    return this.config().title(row).split(/[\s,@._-]+/).filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join('');
  }

  editable(row: T): boolean { return !!this.config().save && (this.config().canEdit?.(row) ?? true); }
  deletable(row: T): boolean { return !!this.config().remove && (this.config().canDelete?.(row) ?? true); }

  edit(row: T | null): void {
    this.viewing.set(null);
    this.formError.set('');
    this.form.set({ row, model: this.config().model!(row) });
  }

  /** Re-draws fields that depend on another field's value. */
  changed(): void { const f = this.form(); if (f) this.form.set({ ...f }); }

  toggle(model: Model, key: string, value: string): void {
    model[key] = model[key].includes(value) ? model[key].filter((v: string) => v !== value) : [...model[key], value];
    this.changed();
  }

  complete(): boolean {
    const f = this.form();
    if (!f) return false;
    return (this.config().fields ?? []).every(x => !x.required || !(x.show?.(f.model, !!f.row) ?? true)
      || (Array.isArray(f.model[x.key]) ? f.model[x.key].length > 0 : String(f.model[x.key] ?? '').trim() !== ''));
  }

  async save(): Promise<void> {
    const f = this.form();
    if (!f || !this.complete()) return;
    this.formError.set('');
    const ok = await this.state.run(async () => { await this.config().save!(f.model, f.row); this.rows.set(await this.config().load()); },
      `${this.config().singular} saved.`);
    if (ok) this.form.set(null);
    else { this.formError.set(this.state.error()); this.state.error.set(''); }   // shown inside the panel
  }

  async remove(row: T): Promise<void> {
    if (!await this.dialog.confirm(`Delete ${this.config().singular.toLowerCase()} "${this.config().title(row)}"? This cannot be undone.`, 'Delete')) return;
    this.viewing.set(null);
    await this.state.run(async () => { await this.config().remove!(row); this.rows.set(await this.config().load()); }, `${this.config().singular} deleted.`);
  }
}
