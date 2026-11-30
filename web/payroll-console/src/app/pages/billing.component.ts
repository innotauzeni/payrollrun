import { Component, inject, signal } from '@angular/core';
import { Api } from '../core/api.service';
import { amount, Billing, Invoice, INVOICE_TONE, STATE_NAME, STATE_TONE } from '../core/saas.models';
import { IconComponent } from '../shared/icon.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';

@Component({
  selector: 'app-billing',
  imports: [IconComponent, MessagesComponent, PageHeaderComponent],
  template: `
    <app-page-header heading="Billing" icon="money" subtitle="Your plan and invoices">
      @if (data(); as d) { @if (d.subscription.planId && d.subscription.state !== 'Free') { <button type="button" class="btn" [disabled]="state.busy()" (click)="raise()"><app-icon name="plus" [size]="16" />Invoice for next month</button> } }
    </app-page-header>
    <app-messages [state]="state" />
    @if (data(); as d) {
      @let s = d.subscription;
      <section class="card mb-5">
        @if (!s.planId) { <p class="text-sm muted">This company has no subscription. Nothing is limited or charged here.</p> }
        @else {
          <div class="mb-3 flex flex-wrap items-center gap-3"><h2 class="text-lg font-semibold">{{ s.planName }}</h2><span class="badge" [class]="tone[s.state]">{{ names[s.state] }}</span></div>
          <div class="grid gap-3 sm:grid-cols-3">
            <div class="panel rounded-xl p-3"><p class="text-sm muted">Employees</p><p class="text-2xl font-semibold">{{ s.employees }}@if (s.maxEmployees) { <span class="text-sm font-normal muted"> of {{ s.maxEmployees }}</span> }</p></div>
            <div class="panel rounded-xl p-3"><p class="text-sm muted">A month now costs</p><p class="text-2xl font-semibold">{{ s.currency }} {{ money(s.monthlyCharge) }}</p></div>
            <div class="panel rounded-xl p-3"><p class="text-sm muted">{{ s.state === 'Trial' ? 'Trial ends' : 'Covered until' }}</p><p class="text-2xl font-semibold">{{ s.coveredUntil ?? 'No end' }}</p></div>
          </div>
          @if (s.state === 'Lapsed') { <p class="error mt-3">New payroll runs are stopped until the open invoice is paid. Your records stay available.</p> }
        }
      </section>
      @if (d.invoices.length) {
        <div class="grid gap-3">
          @for (i of d.invoices; track i.id) {
            <article class="card flex flex-wrap items-center gap-3">
              <div class="min-w-0 flex-1">
                <p class="flex flex-wrap items-center gap-2 font-semibold">{{ i.number }}<span class="badge" [class]="invoiceTone[i.status]">{{ i.status }}</span></p>
                <p class="text-sm muted">{{ i.planName }} · {{ i.periodStart }} to {{ i.periodEnd }} · Employees: {{ i.employees }}{{ i.paymentMethod ? ' · paid by ' + i.paymentMethod : '' }}</p>
              </div>
              <p class="text-xl font-semibold tabular-nums">{{ i.currency }} {{ money(i.amount) }}</p>
              @if (i.status === 'Open') {
                @if (d.onlinePayment) {
                  @if (i.paymentStarted) { <button type="button" class="btn-light" [disabled]="state.busy()" (click)="check(i)">Check payment</button> }
                  <button type="button" class="btn" [disabled]="state.busy()" (click)="pay(i)">Pay online</button>
                } @else { <p class="w-full text-sm muted">Pay the platform operator and quote the invoice number.</p> }
              }
            </article>
          }
        </div>
      }
    }
  `,
})
export class BillingComponent {
  private api = inject(Api);
  readonly state = new PageState();
  readonly data = signal<Billing | null>(null);
  readonly tone = STATE_TONE;
  readonly names = STATE_NAME;
  readonly invoiceTone = INVOICE_TONE;
  readonly money = amount;

  constructor() { void this.state.run(() => this.load()); }

  private async load(): Promise<void> { this.data.set(await this.api.get<Billing>('billing')); }

  async raise(): Promise<void> {
    await this.state.run(async () => { await this.api.post('billing/invoices', {}); await this.load(); });
  }

  async pay(invoice: Invoice): Promise<void> {
    await this.state.run(async () => {
      const start = await this.api.post<{ redirectUrl?: string }>(`billing/invoices/${invoice.id}/pay`, {});
      if (start.redirectUrl) window.location.assign(start.redirectUrl);
      else await this.load();
    });
  }

  async check(invoice: Invoice): Promise<void> {
    let paid = false;
    await this.state.run(async () => {
      paid = (await this.api.post<Invoice>(`billing/invoices/${invoice.id}/check`, {})).status === 'Paid';
      await this.load();
    });
    if (paid) this.state.message.set('Payment received.');
    else if (!this.state.error()) this.state.message.set('Paynow has not confirmed the payment yet.');
  }
}
