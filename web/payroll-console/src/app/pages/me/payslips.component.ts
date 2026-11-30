import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { MyPayslip } from '../../core/self.models';
import { Payslip } from '../../core/run.models';
import { PayLine } from '../../core/payroll.models';
import { DrawerComponent } from '../../shared/drawer.component';
import { IconComponent } from '../../shared/icon.component';
import { MessagesComponent } from '../../shared/messages.component';
import { PageHeaderComponent } from '../../shared/page-header.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-my-payslips',
  imports: [DecimalPipe, FormsModule, DrawerComponent, IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="My payslips" icon="money" subtitle="Released pay and yearly tax statements">
      <label class="flex items-center gap-2 text-sm">Tax year <input class="input !w-24" type="number" name="year" [(ngModel)]="year" min="2000" max="2100"></label>
      <button type="button" class="btn-light" [disabled]="state.busy()" (click)="statement()"><app-icon name="download" [size]="16" />Tax statement</button>
    </app-page-header>
    <app-messages [state]="state" />
    <div class="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
      @for (p of list(); track p.id) {
        <article class="card">
          <div class="flex items-start justify-between"><div><h2 class="font-semibold">{{ p.year }} / {{ p.number }}</h2><p class="text-sm muted">Paid {{ p.payDate }}{{ p.reference ? ' · ' + p.reference : '' }}</p></div>
            <span class="flex h-10 w-10 items-center justify-center rounded-lg bg-brand-100 text-brand-700 dark:bg-brand-900/60 dark:text-brand-200"><app-icon name="money" /></span></div>
          @for (t of p.totals; track t.currency) { <p class="mt-3 text-2xl font-semibold tabular-nums"><span class="text-sm muted">{{ t.currency }}</span> {{ t.netPay | number: '1.2-2' }}</p> }
          <div class="mt-4 flex justify-end gap-2">
            <button type="button" class="btn-light" (click)="view(p)"><app-icon name="eye" [size]="16" />View</button>
            <button type="button" class="btn" (click)="download(p)"><app-icon name="download" [size]="16" />PDF</button>
          </div>
        </article>
      } @empty { @if (!state.busy()) { <p class="card text-sm muted">No payslips yet.</p> } }
    </div>

    @if (slip(); as s) {
      <app-drawer heading="Payslip" [subtitle]="s.employeeName + ' · ' + s.employeeNumber" (closed)="slip.set(null)">
        @for (t of s.totals; track t.currency) {
          <table class="table mb-4"><tbody>
            <tr><th colspan="2">{{ t.currency }}</th></tr>
            @for (l of linesOf(s, t.currency); track $index) { <tr><td>{{ l.name }}</td><td class="num">{{ l.type === 'Deduction' ? '−' : '' }}{{ l.amount | number: '1.2-2' }}</td></tr> }
            <tr><td class="font-semibold">Net pay</td><td class="num text-lg font-semibold">{{ t.netPay | number: '1.2-2' }}</td></tr>
          </tbody></table>
        }
        <button footer type="button" class="btn-light" (click)="slip.set(null)">Close</button>
      </app-drawer>
    }
  `,
})
export class MyPayslipsComponent {
  private api = inject(Api);
  readonly state = new PageState();
  readonly list = signal<MyPayslip[]>([]);
  readonly slip = signal<Payslip | null>(null);
  year = new Date().getFullYear();

  constructor() { void this.state.run(async () => this.list.set(await this.api.get<MyPayslip[]>('self/payslips'))); }

  linesOf(s: Payslip, currency: string): PayLine[] { return s.lines.filter(l => l.currency === currency); }
  async view(p: MyPayslip): Promise<void> { await this.state.run(async () => this.slip.set(await this.api.get<Payslip>(`self/payslips/${p.id}`))); }
  async download(p: MyPayslip): Promise<void> { await this.state.run(() => this.api.download(`self/payslips/${p.id}/pdf`, `payslip-${p.year}-${p.number}.pdf`)); }

  async statement(): Promise<void> {
    const ok = await this.state.run(() => this.api.download(`self/tax-statement?year=${this.year}`, `tax-statement-${this.year}.pdf`));
    if (!ok) this.state.error.set(`There is no tax statement for ${this.year}.`);
  }
}
