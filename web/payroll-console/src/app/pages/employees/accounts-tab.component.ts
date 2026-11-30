import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { BankAccount, EmployeeOptions, words } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-accounts-tab',
  imports: [FormsModule, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <form class="card" (ngSubmit)="save()">
      <div class="mb-3 flex items-center justify-between">
        <h2 class="font-semibold">How net pay is paid</h2>
        @if (canEdit) { <button type="button" class="btn-light" (click)="add()">Add account</button> }
      </div>
      <p class="mb-3 text-sm muted">For each currency, exactly one line takes the remainder. Others take a fixed amount or a percentage.</p>
      <fieldset [disabled]="!canEdit" class="space-y-3">
        @for (a of accounts(); track $index; let i = $index) {
          <div class="grid gap-3 rounded-lg panel p-3 sm:grid-cols-4">
            <label><span class="label">Paid by</span>
              <select class="input" [name]="'method' + i" [(ngModel)]="a.method">
                <option value="Bank">Bank</option><option value="MobileWallet">Mobile wallet</option><option value="Cash">Cash</option>
              </select>
            </label>
            <label><span class="label">Currency</span>
              <select class="input" [name]="'currency' + i" [(ngModel)]="a.currency">
                @for (c of options().currencies; track c.id) { @if (c.isActive || c.code === a.currency) { <option [value]="c.code">{{ c.code }}</option> } }
              </select>
            </label>
            @if (a.method === 'Bank') {
              <label><span class="label">Bank</span>
                <select class="input" [name]="'bankId' + i" [(ngModel)]="a.bankId">
                  @for (b of options().banks; track b.id) { @if (b.isActive || b.id === a.bankId) { <option [ngValue]="b.id">{{ b.name }}</option> } }
                </select>
              </label>
              <label><span class="label">Branch code</span><input class="input" [name]="'branchCode' + i" [(ngModel)]="a.branchCode" maxlength="20"></label>
            }
            @if (a.method !== 'Cash') {
              <label><span class="label">{{ a.method === 'Bank' ? 'Account number' : 'Wallet number' }}</span><input class="input" [name]="'accountNumber' + i" [(ngModel)]="a.accountNumber" maxlength="34"></label>
              <label><span class="label">Account name</span><input class="input" [name]="'accountName' + i" [(ngModel)]="a.accountName" maxlength="200"></label>
            }
            <label><span class="label">Share</span>
              <select class="input" [name]="'splitType' + i" [(ngModel)]="a.splitType">
                @for (s of splits; track s) { <option [value]="s">{{ words(s) }}</option> }
              </select>
            </label>
            @if (a.splitType !== 'Remainder') {
              <label><span class="label">{{ a.splitType === 'Percent' ? 'Percentage' : 'Amount' }}</span><input class="input" type="number" step="0.01" min="0" [name]="'splitValue' + i" [(ngModel)]="a.splitValue"></label>
            }
            @if (canEdit) { <div class="flex items-end"><button type="button" class="btn-light" (click)="remove(i)">Remove</button></div> }
          </div>
        } @empty { <p class="text-sm muted">No payment details yet.</p> }
      </fieldset>
      @if (canEdit) { <div class="mt-4 flex justify-end"><button class="btn" [disabled]="state.busy() || !loaded()">Save payment details</button></div> }
    </form>
  `,
})
export class AccountsTabComponent implements OnInit {
  private api = inject(Api);
  readonly employeeId = input.required<string>();
  readonly options = input.required<EmployeeOptions>();
  readonly canEdit = inject(AuthService).can('pay.manage');
  readonly splits = ['Remainder', 'Amount', 'Percent'];
  readonly words = words;
  readonly state = new PageState();
  readonly accounts = signal<BankAccount[]>([]);
  /** Saving replaces the whole set, so it waits until the current set has arrived. */
  readonly loaded = signal(false);

  ngOnInit(): void {
    void this.state.run(async () => {
      this.accounts.set(await this.api.get<BankAccount[]>(this.url()));
      this.loaded.set(true);
    });
  }

  add(): void {
    const currency = this.options().currencies.find(c => c.isBase)?.code ?? '';
    const taken = this.accounts().some(a => a.currency === currency && a.splitType === 'Remainder');
    this.accounts.update(list => [...list, {
      method: 'Bank', currency, bankId: null, branchCode: null, accountName: null, accountNumber: null,
      splitType: taken ? 'Percent' : 'Remainder', splitValue: 0,
    }]);
  }

  remove(index: number): void { this.accounts.update(list => list.filter((_, i) => i !== index)); }

  async save(): Promise<void> {
    await this.state.run(async () => this.accounts.set(await this.api.put<BankAccount[]>(this.url(), this.accounts())), 'Payment details saved.');
  }

  private url(): string { return `employees/${this.employeeId()}/bank-accounts`; }
}
