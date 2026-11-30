import { DecimalPipe, KeyValuePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { RuleSet } from '../core/payroll.models';
import { MessagesComponent } from '../shared/messages.component';
import { PageState } from '../shared/page';

interface Form { id: string | null; name: string; effectiveFrom: string; source: string; json: string }
import { PageHeaderComponent } from '../shared/page-header.component';
import { DialogService } from '../shared/dialog.component';

@Component({
  selector: 'app-rules',
  imports: [PageHeaderComponent, FormsModule, MessagesComponent, DecimalPipe, KeyValuePipe],
  template: `
    <app-page-header heading="Tax rules" icon="percent" subtitle="Statutory figures by effective date"></app-page-header>
    <app-messages [state]="state" />

    @if (form(); as f) {
      <form class="card mb-4 grid gap-3 sm:grid-cols-2" (ngSubmit)="save(f)">
        <label><span class="label">Name</span><input class="input" name="name" [(ngModel)]="f.name" maxlength="200" required></label>
        <label><span class="label">Applies from</span><input class="input" type="date" name="effectiveFrom" [(ngModel)]="f.effectiveFrom" required></label>
        <label class="sm:col-span-2"><span class="label">Source and what still needs checking</span><textarea class="input" rows="3" name="source" [(ngModel)]="f.source" maxlength="2000" required></textarea></label>
        <label class="sm:col-span-2"><span class="label">Figures (JSON). Amounts are in the base currency unless a table says otherwise.</span>
          <textarea class="input font-mono" rows="20" name="json" [(ngModel)]="f.json" spellcheck="false" required></textarea></label>
        <div class="flex justify-end gap-2 sm:col-span-2">
          <button type="button" class="btn-light" (click)="form.set(null)">Cancel</button>
          <button class="btn" [disabled]="state.busy()">Save as draft</button>
        </div>
      </form>
    }

    @for (s of sets(); track s.id) {
      <div class="card mb-4">
        <div class="mb-2 flex flex-wrap items-center justify-between gap-2">
          <h2 class="font-semibold">{{ s.name }}
            <span class="badge ml-2" [class.badge-on]="s.isApproved" [class.badge-off]="!s.isApproved">{{ s.isApproved ? 'Approved' : 'Not approved' }}</span>
          </h2>
          <div class="flex gap-2">
            <button type="button" class="btn-light" (click)="open.set(open() === s.id ? '' : s.id)">{{ open() === s.id ? 'Hide figures' : 'Show figures' }}</button>
            @if (canEdit) {
              <button type="button" class="btn-light" (click)="edit(s, true)">Copy</button>
              @if (!s.isApproved) {
                <button type="button" class="btn-light" (click)="edit(s, false)">Edit</button>
                <button type="button" class="btn-light" (click)="remove(s)">Delete</button>
                <button type="button" class="btn" [disabled]="state.busy()" (click)="approve(s)">Approve</button>
              }
            }
          </div>
        </div>
        <p class="text-sm muted">Applies from {{ s.effectiveFrom }}@if (s.approvedBy) { · approved by {{ s.approvedBy }} }</p>
        <p class="mt-2 text-sm">{{ s.source }}</p>

        @if (open() === s.id) {
          <div class="mt-4 grid gap-4 lg:grid-cols-2">
            @for (t of s.rules.taxTables; track t.currency + t.frequency) {
              <div class="overflow-x-auto">
                <h3 class="label">{{ t.currency }} · {{ t.frequency }}</h3>
                <table class="table">
                  <thead><tr><th>Income up to</th><th class="text-right">Rate</th><th class="text-right">Deduct</th></tr></thead>
                  <tbody>
                    @for (b of t.bands; track $index) {
                      <tr><td>{{ b.upper === null || b.upper === undefined ? 'No limit' : (b.upper | number: '1.2-2') }}</td><td class="text-right">{{ b.rate }}%</td><td class="text-right">{{ b.deduct | number: '1.2-2' }}</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            }
          </div>
          <h3 class="label mt-4">Other figures</h3>
          <dl class="grid gap-x-6 text-sm sm:grid-cols-2">
            @for (e of s.rules | keyvalue; track e.key) {
              @if (e.key !== 'taxTables') { <div class="flex justify-between border-b border-slate-100 py-1 dark:border-slate-800"><dt class="muted">{{ label(e.key) }}</dt><dd>{{ e.value ?? 'Not set' }}</dd></div> }
            }
          </dl>
        }
      </div>
    }
  `,
})
export class RulesComponent {
  private dialog = inject(DialogService);
  private api = inject(Api);
  readonly canEdit = inject(AuthService).can('rules.manage');
  readonly state = new PageState();
  readonly sets = signal<RuleSet[]>([]);
  readonly form = signal<Form | null>(null);
  readonly open = signal('');

  constructor() { void this.state.run(() => this.load()); }

  /** "nssaCeilingMonthly" reads as "Nssa ceiling monthly". */
  label(key: string | number | symbol): string {
    const spaced = String(key).replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
    return spaced.charAt(0).toUpperCase() + spaced.slice(1);
  }

  edit(s: RuleSet, copy: boolean): void {
    this.form.set({
      id: copy ? null : s.id, name: copy ? `${s.name} (copy)` : s.name, effectiveFrom: s.effectiveFrom, source: s.source,
      json: JSON.stringify(s.rules, null, 2),
    });
    window.scrollTo({ top: 0 });
  }

  async save(f: Form): Promise<void> {
    let rules: unknown;
    try { rules = JSON.parse(f.json); } catch { this.state.error.set('The figures are not valid JSON.'); return; }
    const body = { name: f.name, effectiveFrom: f.effectiveFrom, source: f.source, rules };
    const ok = await this.state.run(async () => {
      await (f.id ? this.api.put(`tax-rules/${f.id}`, body) : this.api.post('tax-rules', body));
      await this.load();
    }, 'Saved as a draft.');
    if (ok) this.form.set(null);
  }

  async approve(s: RuleSet): Promise<void> {
    if (!await this.dialog.confirm(`Approve "${s.name}"? Confirm that every figure has been checked. An approved set cannot be changed.`)) return;
    await this.state.run(async () => {
      await this.api.post(`tax-rules/${s.id}/approve`, {});
      await this.load();
    }, 'Approved.');
  }

  async remove(s: RuleSet): Promise<void> {
    if (!await this.dialog.confirm(`Delete the draft "${s.name}"?`)) return;
    await this.state.run(async () => {
      await this.api.delete(`tax-rules/${s.id}`);
      await this.load();
    }, 'Deleted.');
  }

  private async load(): Promise<void> { this.sets.set(await this.api.get<RuleSet[]>('tax-rules')); }
}
