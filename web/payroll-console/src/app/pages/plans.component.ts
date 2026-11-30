import { Component, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api.service';
import { amount, Invoice, INVOICE_TONE, Plan, PlatformSettings, price, STATE_NAME, STATE_TONE, Subscription } from '../core/saas.models';
import { DialogService } from '../shared/dialog.component';
import { DrawerComponent } from '../shared/drawer.component';
import { MessagesComponent } from '../shared/messages.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { PageState } from '../shared/page';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

@Component({
  selector: 'app-plans',
  imports: [FormsModule, DrawerComponent, MessagesComponent, PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Plans and billing" icon="money" subtitle="What companies pay, and who may sign up" />
    <div class="mb-4 flex flex-wrap gap-2" role="tablist">
      @for (t of tabs; track t) { <button type="button" role="tab" [attr.aria-selected]="tab() === t" [class]="tab() === t ? 'btn' : 'btn-light'" (click)="open(t)">{{ t }}</button> }
    </div>

    @switch (tab()) {
      @case ('Plans') { <app-resource-list [config]="plans" /> }
      @case ('Subscriptions') { <app-resource-list [config]="companies" /> }
      @case ('Invoices') { <app-resource-list [config]="invoices" /> }
      @case ('Sign-up') {
        <app-messages [state]="state" />
        @if (settings(); as s) {
          <form class="card grid max-w-xl gap-4" (ngSubmit)="saveSettings(s)">
            <label class="flex items-center gap-3 text-sm"><input type="checkbox" class="switch" name="signUpEnabled" [(ngModel)]="s.signUpEnabled">
              <span><span class="font-medium">Companies may sign up themselves</span><span class="block text-xs muted">Needs at least one active plan marked as offered. Email addresses are not verified.</span></span></label>
            <label><span class="label">Free trial, days</span><input class="input" type="number" name="trialDays" min="0" max="365" [(ngModel)]="s.trialDays"></label>
            <label><span class="label">Grace after the trial or paid period, days</span><input class="input" type="number" name="graceDays" min="0" max="365" [(ngModel)]="s.graceDays"></label>
            <p class="text-sm muted">Sign-up page: <span class="font-medium break-all">{{ signUpUrl }}</span></p>
            <div class="flex justify-end"><button class="btn" [disabled]="state.busy()">Save</button></div>
          </form>
        }
      }
    }

    @if (paying(); as i) {
      <app-drawer heading="Record a payment" [subtitle]="i.companyName + ' · ' + i.number + ' · ' + i.currency + ' ' + money(i.amount)" (closed)="paying.set(null)">
        @if (state.error()) { <p class="error mb-4" role="alert">{{ state.error() }}</p> }
        <form id="paid-form" class="grid gap-4" (ngSubmit)="markPaid(i)">
          <label><span class="label">How it was paid</span><input class="input" name="method" maxlength="50" [(ngModel)]="payment.method"></label>
          <label><span class="label">Reference</span><input class="input" name="reference" maxlength="100" [(ngModel)]="payment.reference"></label>
        </form>
        <button footer type="button" class="btn-light" (click)="paying.set(null)">Cancel</button>
        <button footer type="submit" form="paid-form" class="btn" [disabled]="state.busy() || !payment.method.trim()">Mark as paid</button>
      </app-drawer>
    }
  `,
})
export class PlansComponent {
  private api = inject(Api);
  private dialog = inject(DialogService);
  private list = viewChild(ResourceListComponent);
  private planList: Plan[] = [];
  readonly state = new PageState();
  readonly tabs = ['Plans', 'Subscriptions', 'Invoices', 'Sign-up'] as const;
  readonly tab = signal<'Plans' | 'Subscriptions' | 'Invoices' | 'Sign-up'>('Plans');
  readonly settings = signal<PlatformSettings | null>(null);
  readonly paying = signal<Invoice | null>(null);
  readonly money = amount;
  readonly signUpUrl = new URL('signup', document.baseURI).href;
  payment = { method: '', reference: '' };

  readonly plans: Resource<Plan> = {
    singular: 'Plan',
    load: () => this.api.get<Plan[]>('plans'),
    id: p => p.id,
    title: p => p.name,
    subtitle: p => price(p),
    active: p => p.isActive,
    tags: p => [p.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Inactive', tone: 'badge-off' }, ...(p.isPublic ? [{ text: 'Offered', tone: 'badge-info' as const }] : [])],
    columns: [{ label: 'Employees', value: p => p.maxEmployees ? `Up to ${p.maxEmployees}` : 'No limit' }, { label: 'Companies', value: p => String(p.companies ?? 0) }, { label: 'On sign-up', value: p => p.isPublic ? 'Offered' : 'Hidden' }],
    details: p => [['Name', p.name], ['Price', price(p)], ['Employee limit', p.maxEmployees ? String(p.maxEmployees) : 'None'], ['Description', p.description ?? ''], ['Companies on it', String(p.companies ?? 0)]],
    fields: [
      { key: 'name', label: 'Name', required: true, max: 100 },
      { key: 'currency', label: 'Currency', required: true, max: 3, hint: 'Must be the currency your Paynow integration charges in.' },
      { key: 'monthlyFee', label: 'Fee each month', type: 'number' },
      { key: 'feePerEmployee', label: 'Fee per employee', type: 'number' },
      { key: 'maxEmployees', label: 'Employee limit', type: 'number', hint: 'Empty for no limit' },
      { key: 'description', label: 'Description', type: 'textarea', wide: true, max: 300 },
      { key: 'isPublic', label: 'Offer on the sign-up page', type: 'checkbox' },
      { key: 'isActive', label: 'Active', type: 'checkbox' },
    ],
    model: p => ({ name: p?.name ?? '', currency: p?.currency ?? 'USD', monthlyFee: p?.monthlyFee ?? 0, feePerEmployee: p?.feePerEmployee ?? 0, maxEmployees: p?.maxEmployees ?? null, description: p?.description ?? '', isPublic: p?.isPublic ?? true, isActive: p?.isActive ?? true }),
    save: (m, p) => {
      const body = { ...m, monthlyFee: m['monthlyFee'] || 0, feePerEmployee: m['feePerEmployee'] || 0, maxEmployees: m['maxEmployees'] || null };
      return p ? this.api.put(`plans/${p.id}`, body) : this.api.post('plans', body);
    },
    remove: p => this.api.delete(`plans/${p.id}`),
    canCreate: true,
  };

  readonly companies: Resource<Subscription> = {
    singular: 'Subscription',
    load: async () => {
      this.planList = await this.api.get<Plan[]>('plans');
      return this.api.get<Subscription[]>('plans/subscriptions');
    },
    id: s => s.clientId,
    title: s => s.companyName,
    subtitle: s => s.planName ?? 'No plan',
    tags: s => [{ text: STATE_NAME[s.state], tone: STATE_TONE[s.state] }],
    columns: [{ label: 'State', value: s => STATE_NAME[s.state] }, { label: 'Employees', value: s => String(s.employees) }, { label: 'A month', value: s => s.currency ? `${s.currency} ${amount(s.monthlyCharge)}` : '' }, { label: 'Covered until', value: s => s.coveredUntil ?? '' }],
    details: s => [['Company', s.companyName], ['Plan', s.planName ?? 'None'], ['State', STATE_NAME[s.state]], ['Trial ends', s.trialEndsOn ?? ''], ['Paid until', s.paidThrough ?? ''], ['Employees', String(s.employees)]],
    fields: [
      { key: 'planId', label: 'Plan', type: 'select', wide: true, options: () => [{ value: '', label: 'No plan (nothing limited)' }, ...this.planList.map(p => ({ value: p.id, label: p.name }))] },
      { key: 'trialEndsOn', label: 'Trial ends', type: 'date', hint: 'Empty for a new trial of the usual length' },
      { key: 'paidThrough', label: 'Paid until', type: 'date' },
    ],
    model: s => ({ planId: s?.planId ?? '', trialEndsOn: s?.trialEndsOn ?? '', paidThrough: s?.paidThrough ?? '' }),
    save: (m, s) => this.api.put(`plans/subscriptions/${s!.clientId}`, { planId: m['planId'] || null, trialEndsOn: m['trialEndsOn'] || null, paidThrough: m['paidThrough'] || null }),
  };

  readonly invoices: Resource<Invoice> = {
    singular: 'Invoice',
    load: () => this.api.get<Invoice[]>('plans/invoices'),
    id: i => i.id,
    title: i => i.companyName,
    subtitle: i => i.number,
    tags: i => [{ text: i.status, tone: INVOICE_TONE[i.status] }],
    columns: [{ label: 'Amount', value: i => `${i.currency} ${amount(i.amount)}` }, { label: 'Period', value: i => `${i.periodStart} to ${i.periodEnd}` }, { label: 'State', value: i => i.status }],
    details: i => [['Company', i.companyName], ['Number', i.number], ['Plan', i.planName], ['Period', `${i.periodStart} to ${i.periodEnd}`], ['Employees', String(i.employees)], ['Amount', `${i.currency} ${amount(i.amount)}`], ['State', i.status], ['Paid by', i.paymentMethod ?? ''], ['Reference', i.paymentReference ?? '']],
    actions: [
      { label: 'Record payment', icon: 'check', show: i => i.status === 'Open', run: i => { this.payment = { method: '', reference: '' }; this.state.error.set(''); this.paying.set(i); } },
      { label: 'Cancel invoice', icon: 'close', show: i => i.status === 'Open', run: i => this.voidInvoice(i) },
    ],
  };

  async open(tab: 'Plans' | 'Subscriptions' | 'Invoices' | 'Sign-up'): Promise<void> {
    this.tab.set(tab);
    this.state.error.set('');
    this.state.message.set('');
    if (tab === 'Sign-up') await this.state.run(async () => this.settings.set(await this.api.get<PlatformSettings>('plans/settings')));
  }

  async saveSettings(settings: PlatformSettings): Promise<void> {
    await this.state.run(async () => this.settings.set(await this.api.put<PlatformSettings>('plans/settings', settings)), 'Saved.');
  }

  async markPaid(invoice: Invoice): Promise<void> {
    if (!await this.state.run(() => this.api.post(`plans/invoices/${invoice.id}/paid`, { method: this.payment.method, reference: this.payment.reference || null }))) return;
    this.paying.set(null);
    await this.list()?.reload();
  }

  async voidInvoice(invoice: Invoice): Promise<void> {
    if (!await this.dialog.confirm(`Cancel invoice ${invoice.number}?`, 'Cancel invoice')) return;
    const list = this.list();
    if (list && await list.state.run(() => this.api.post(`plans/invoices/${invoice.id}/void`, {}))) await list.reload();
  }
}
