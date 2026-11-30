import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { ImportResult } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';
import { PageHeaderComponent } from '../../shared/page-header.component';

@Component({
  selector: 'app-import',
  imports: [PageHeaderComponent, FormsModule, MessagesComponent, RouterLink],
  template: `
    <app-page-header heading="Import employees" icon="upload" subtitle="Add many employees from Excel"></app-page-header>
    <app-messages [state]="state" />
    @if (!allowed) { <p class="error">Importing also needs the right to add employees and to change pay.</p> }
    @else {
      <div class="card mb-4 max-w-3xl space-y-4">
        <div>
          <p class="mb-2 text-sm">1. Download the template and fill it in. Create pay groups and banks under Company setup first.</p>
          <button type="button" class="btn-light" (click)="template()">Download template</button>
        </div>
        <div>
          <label class="mb-1 block text-sm" for="file">2. Choose the filled-in file</label>
          <input id="file" type="file" accept=".xlsx" class="text-sm" (change)="pick($event)">
        </div>
        <label class="flex items-center gap-2 text-sm">
          <input type="checkbox" name="createLists" [(ngModel)]="createLists" (ngModelChange)="result.set(null)">
          Create departments, cost centres, grades, job titles and unions that do not exist yet
        </label>
        <div class="flex flex-wrap gap-2">
          <button type="button" class="btn-light" [disabled]="state.busy() || !file()" (click)="run(true)">3. Check the file</button>
          <button type="button" class="btn" [disabled]="state.busy() || !ready()" (click)="run(false)">4. Import</button>
        </div>
      </div>
    }

    @if (result(); as r) {
      <div class="card max-w-3xl">
        @if (r.errors.length) {
          <h2 class="mb-2 font-semibold text-red-700 dark:text-red-400">Nothing was imported. Fix these and check again.</h2>
          <div class="overflow-x-auto">
            <table class="table">
              <thead><tr><th>Sheet</th><th>Row</th><th>Column</th><th>Problem</th></tr></thead>
              <tbody>
                @for (e of r.errors; track $index) { <tr><td>{{ e.sheet }}</td><td>{{ e.row }}</td><td>{{ e.column }}</td><td>{{ e.message }}</td></tr> }
              </tbody>
            </table>
          </div>
        } @else {
          <h2 class="mb-2 font-semibold">{{ r.imported ? 'Imported' : 'The file is ready to import' }}</h2>
          <p class="text-sm">{{ r.employees }} employees, {{ r.recurringItems }} recurring items, {{ r.bankAccounts }} bank or wallet details.</p>
          @if (r.newLookups.length) { <p class="mt-2 text-sm muted">New list entries: {{ r.newLookups.join(', ') }}</p> }
          @if (r.imported) { <a routerLink="/employees" class="btn mt-3">View employees</a> }
        }
      </div>
    }
  `,
})
export class ImportComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  readonly allowed = this.auth.can('employees.manage') && this.auth.can('pay.manage');
  readonly state = new PageState();
  readonly file = signal<File | null>(null);
  readonly result = signal<ImportResult | null>(null);
  createLists = false;

  /** Importing is offered only after the same file passed the check. */
  ready(): boolean { const r = this.result(); return !!r && !r.imported && r.errors.length === 0; }

  pick(event: Event): void {
    this.file.set((event.target as HTMLInputElement).files?.[0] ?? null);
    this.result.set(null);
  }

  async template(): Promise<void> { await this.state.run(() => this.api.download('employees/import/template', 'employee-import.xlsx')); }

  async run(checkOnly: boolean): Promise<void> {
    const form = new FormData();
    form.append('file', this.file()!);
    this.result.set(null);
    await this.state.run(async () => this.result.set(await this.api.upload<ImportResult>(
      `employees/import?checkOnly=${checkOnly}&createMissingLookups=${this.createLists}`, form)));
  }
}
