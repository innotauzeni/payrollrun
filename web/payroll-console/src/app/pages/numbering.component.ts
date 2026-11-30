import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { CompanyService } from '../core/company.service';
import { DrawerComponent } from '../shared/drawer.component';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';

interface Sequence { type: string; label: string; prefix: string; suffix: string; padding: number; nextNumber: number; automatic: boolean; resetsYearly: boolean; preview: string; canBeManual: boolean }

const ICONS: Record<string, string> = { EMPLOYEE: 'group', PAYRUN: 'money', PAYSLIP: 'money', LOAN: 'money', LEAVE: 'calendar', REQUEST: 'mail', INVOICE: 'list' };

@Component({
  selector: 'app-numbering',
  imports: [FormsModule, DrawerComponent, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Document numbering" icon="list" [subtitle]="platform ? 'The platform\\'s own numbers. Choose a company at the top to see its numbering.' : 'How records are numbered'" />
    <app-messages [state]="state" />
    <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
      @for (s of list(); track s.type) {
        <article class="card anim-rise flex flex-col transition hover:-translate-y-1 hover:shadow-xl">
          <div class="flex items-start gap-3">
            <span class="icon-tile"><app-icon [name]="icons[s.type]" [size]="22" /></span>
            <div class="min-w-0 flex-1"><h2 class="font-bold">{{ s.label }}</h2>
              <p class="text-xs muted">{{ s.automatic ? 'Given automatically' : 'Typed by hand' }}{{ s.resetsYearly ? ' · starts again each year' : '' }}</p></div>
            <button type="button" class="icon-btn" [attr.aria-label]="'Edit ' + s.label" (click)="edit(s)"><app-icon name="edit" /></button>
          </div>
          <p class="panel mt-4 rounded-xl px-4 py-3 text-center font-mono text-lg font-bold break-all text-slate-900 dark:text-white">{{ s.automatic ? s.preview : '—' }}</p>
          <p class="mt-2 text-center text-xs muted">Next number: {{ s.nextNumber }}</p>
        </article>
      } @empty { @if (state.busy()) { @for (i of [1, 2, 3]; track i) { <span class="skeleton h-44"></span> } } }
    </div>

    @if (editing(); as e) {
      <app-drawer [heading]="e.label" subtitle="Numbers already given do not change" (closed)="editing.set(null)">
        @if (panel.error()) { <p class="error mb-4" role="alert">{{ panel.error() }}</p> }
        <form id="numbering-form" class="grid gap-4 sm:grid-cols-2" (ngSubmit)="save(e)">
          @if (e.canBeManual) { <label class="flex items-center gap-3 text-sm sm:col-span-2"><input type="checkbox" class="switch" name="automatic" [(ngModel)]="e.automatic"><span><span class="font-semibold">Give a number when it is left empty</span><span class="block text-xs muted">Off: every employee number is typed.</span></span></label> }
          <label><span class="label">Prefix</span><input class="input" name="prefix" maxlength="20" [(ngModel)]="e.prefix"></label>
          <label><span class="label">Suffix</span><input class="input" name="suffix" maxlength="20" [(ngModel)]="e.suffix"></label>
          <label><span class="label">Digits</span><input class="input" type="number" min="1" max="12" name="padding" [(ngModel)]="e.padding"></label>
          <label><span class="label">Next number</span><input class="input" type="number" min="1" name="nextNumber" [(ngModel)]="e.nextNumber"></label>
          <label class="flex items-center gap-3 text-sm sm:col-span-2"><input type="checkbox" class="switch" name="resetsYearly" [(ngModel)]="e.resetsYearly"><span><span class="font-semibold">Start at 1 each year</span><span class="block text-xs muted">The prefix or suffix then needs the year.</span></span></label>
          <p class="warn sm:col-span-2">Write {{ '{YYYY}' }} for the year, {{ '{YY}' }} for its last two digits and {{ '{MM}' }} for the month.</p>
          <p class="panel rounded-xl px-4 py-3 text-center font-mono text-lg font-bold break-all sm:col-span-2" aria-live="polite">{{ sample(e) }}</p>
        </form>
        <button footer type="button" class="btn-light" (click)="editing.set(null)">Cancel</button>
        <button footer type="submit" form="numbering-form" class="btn" [disabled]="panel.busy()"><app-icon name="check" [size]="16" />Save</button>
      </app-drawer>
    }
  `,
})
export class NumberingComponent {
  private api = inject(Api);
  readonly platform = !inject(AuthService).user()?.clientId && !inject(CompanyService).id();
  readonly state = new PageState();
  readonly panel = new PageState();
  readonly list = signal<Sequence[]>([]);
  readonly editing = signal<Sequence | null>(null);
  readonly icons = ICONS;

  constructor() { void this.state.run(async () => this.list.set(await this.api.get<Sequence[]>('numbering'))); }

  edit(s: Sequence): void { this.panel.error.set(''); this.editing.set({ ...s }); }

  sample(s: Sequence): string {
    const now = new Date();
    const fill = (t: string) => t.replaceAll('{YYYY}', String(now.getFullYear())).replaceAll('{YY}', String(now.getFullYear()).slice(2)).replaceAll('{MM}', String(now.getMonth() + 1).padStart(2, '0'));
    return fill(s.prefix) + String(s.nextNumber || 1).padStart(Math.min(12, Math.max(1, s.padding || 1)), '0') + fill(s.suffix);
  }

  async save(s: Sequence): Promise<void> {
    if (!await this.panel.run(() => this.api.put(`numbering/${s.type}`, s))) return;
    this.editing.set(null);
    await this.state.run(async () => this.list.set(await this.api.get<Sequence[]>('numbering')), 'Numbering saved.');
  }
}
