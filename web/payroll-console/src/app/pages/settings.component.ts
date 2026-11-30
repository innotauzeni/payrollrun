import { Component, computed, inject, OnDestroy, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AppearanceService, ColourKey, DEFAULT_COLOURS, Look } from '../core/appearance.service';
import { AuthService } from '../core/auth.service';
import { CompanyService } from '../core/company.service';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';

const COLOURS: { key: ColourKey; label: string }[] = [
  { key: 'primaryColor', label: 'Main colour (buttons, links, payslips)' }, { key: 'sidebarBackground', label: 'Sidebar background' },
  { key: 'sidebarText', label: 'Sidebar text' }, { key: 'sidebarActiveBackground', label: 'Selected menu background' },
  { key: 'sidebarActiveText', label: 'Selected menu text' }, { key: 'topbarBackground', label: 'Top bar background' }, { key: 'topbarText', label: 'Top bar text' },
];

const preset = (primaryColor: string, sidebarBackground: string, sidebarActiveBackground: string): Look =>
  ({ primaryColor, sidebarBackground, sidebarText: '#f8fafc', sidebarActiveBackground, sidebarActiveText: '#0f172a' });

const PRESETS: { name: string; look: Look }[] = [
  { name: 'Teal (built in)', look: {} },
  { name: 'Blue', look: preset('#1d4ed8', '#0f1e45', '#93c5fd') },
  { name: 'Indigo', look: preset('#4338ca', '#1e1b4b', '#a5b4fc') },
  { name: 'Green', look: preset('#15803d', '#052e16', '#86efac') },
  { name: 'Maroon', look: preset('#9f1239', '#3f0716', '#fda4af') },
  { name: 'Graphite', look: preset('#334155', '#0f172a', '#cbd5e1') },
];

@Component({
  selector: 'app-settings',
  imports: [FormsModule, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="General settings" icon="settings" [subtitle]="level()" />
    <app-messages [state]="state" />
    @if (draft(); as d) {
      <div class="grid gap-5 xl:grid-cols-[1fr_20rem]">
        <div class="space-y-5">
          <section class="card">
            <h2 class="mb-3 font-semibold">Ready-made colours</h2>
            <div class="flex flex-wrap gap-2">
              @for (p of presets; track p.name) {
                <button type="button" class="btn-light" (click)="applyPreset(p.look)">
                  <span class="flex overflow-hidden rounded" aria-hidden="true">
                    <span class="h-4 w-4" [style.background]="p.look.sidebarBackground ?? defaults.sidebarBackground"></span>
                    <span class="h-4 w-4" [style.background]="p.look.primaryColor ?? defaults.primaryColor"></span>
                  </span>{{ p.name }}
                </button>
              }
            </div>
          </section>
          <section class="card">
            <h2 class="mb-3 font-semibold">Your colours</h2>
            <div class="grid gap-3 sm:grid-cols-2">
              @for (c of colours; track c.key) {
                <div>
                  <span class="label">{{ c.label }}</span>
                  <div class="flex items-center gap-2">
                    <input type="color" class="h-10 w-14 shrink-0 cursor-pointer rounded-lg border border-slate-300 bg-white p-1 dark:border-slate-700 dark:bg-slate-950"
                           [attr.aria-label]="c.label" [value]="d[c.key] || defaults[c.key]" (input)="set(c.key, $any($event.target).value)">
                    <input class="input font-mono" [attr.name]="c.key" maxlength="7" [attr.aria-label]="c.label + ' code'" placeholder="Built in or inherited"
                           [value]="d[c.key] ?? ''" (input)="set(c.key, $any($event.target).value)">
                    @if (d[c.key]) { <button type="button" class="icon-btn" [attr.aria-label]="'Reset ' + c.label" (click)="set(c.key, null)"><app-icon name="close" [size]="15" /></button> }
                  </div>
                </div>
              }
            </div>
          </section>
          <section class="card grid gap-3">
            <h2 class="font-semibold">System and payslips</h2>
            <label><span class="label">System name</span><input class="input max-w-md" name="systemName" maxlength="60" placeholder="Payroll" [value]="d.systemName ?? ''" (input)="set('systemName', $any($event.target).value)"></label>
            <label><span class="label">Message printed at the bottom of payslips</span><textarea class="input" name="payslipMessage" rows="2" maxlength="500" [value]="d.payslipMessage ?? ''" (input)="set('payslipMessage', $any($event.target).value)"></textarea></label>
          </section>
          <div class="flex flex-wrap items-center gap-2">
            <button type="button" class="btn" [disabled]="state.busy() || !valid()" (click)="save()">Save settings</button>
            <button type="button" class="btn-light" (click)="load()">Discard changes</button>
            <span class="text-sm muted">Colours show straight away; save to keep them.</span>
          </div>
        </div>
        <aside class="card h-fit text-sm">
          <h2 class="mb-2 font-semibold">Preview</h2>
          <div class="sidebar mb-3 rounded-xl p-3"><p class="side-muted mb-1 text-xs uppercase">Payroll</p><p class="side-active rounded-lg px-3 py-1.5">Selected menu</p><p class="px-3 py-1.5">Another menu</p></div>
          <button type="button" class="btn w-full">Sample button</button>
          <p class="mt-2"><span class="link font-medium">Sample link</span></p>
        </aside>
      </div>
    }
  `,
})
export class SettingsComponent implements OnDestroy {
  private api = inject(Api);
  private appearance = inject(AppearanceService);
  private auth = inject(AuthService);
  private company = inject(CompanyService);
  readonly state = new PageState();
  readonly draft = signal<Look | null>(null);
  readonly colours = COLOURS;
  readonly presets = PRESETS;
  readonly defaults = DEFAULT_COLOURS;
  readonly level = computed(() => this.auth.user()?.clientId ? 'For your company'
    : this.company.id() ? 'For the company chosen at the top. Empty values follow the platform.'
    : 'Platform default, used by every company that has not set its own. Choose a company at the top to change just that one.');
  readonly valid = computed(() => COLOURS.every(c => !this.draft()?.[c.key] || /^#[0-9a-fA-F]{6}$/.test(this.draft()![c.key]!)));

  constructor() { void this.load(); }
  ngOnDestroy(): void { this.appearance.restore(); }

  async load(): Promise<void> {
    await this.state.run(async () => this.draft.set(await this.api.get<Look>('settings/general')));
    this.appearance.restore();
  }

  set(key: keyof Look, value: string | null): void {
    this.draft.update(d => ({ ...d, [key]: value || null }));
    this.show();
  }

  applyPreset(look: Look): void {
    const cleared = Object.fromEntries(COLOURS.map(c => [c.key, null]));
    this.draft.update(d => ({ ...d, ...cleared, ...look }));
    this.show();
  }

  async save(): Promise<void> {
    const ok = await this.state.run(async () => this.draft.set(await this.api.put<Look>('settings/general', this.draft())), 'Settings saved.');
    if (ok) await this.appearance.refresh();
  }

  private show(): void {
    const d = this.draft() ?? {};
    const current = this.appearance.look() ?? {};
    this.appearance.preview({ ...current, ...Object.fromEntries(Object.entries(d).filter(([, v]) => v)) });
  }
}
