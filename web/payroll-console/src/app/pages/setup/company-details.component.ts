import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { CompanySettings } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-company-details',
  imports: [FormsModule, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    @if (data(); as d) {
      <form class="card grid max-w-2xl gap-3 sm:grid-cols-2" (ngSubmit)="save(d)">
        <fieldset class="contents" [disabled]="!canEdit()">
          <label><span class="label">ZIMRA tax number (BP or TIN)</span><input class="input" name="taxNumber" [(ngModel)]="d.taxNumber" maxlength="50"></label>
          <label><span class="label">NSSA employer number</span><input class="input" name="nssaNumber" [(ngModel)]="d.nssaNumber" maxlength="50"></label>
          <label><span class="label">ZIMDEF number</span><input class="input" name="zimdefNumber" [(ngModel)]="d.zimdefNumber" maxlength="50"></label>
          <label><span class="label">NEC number</span><input class="input" name="necNumber" [(ngModel)]="d.necNumber" maxlength="50"></label>
          <label><span class="label">Accident insurance (APWCS) rate %</span><input class="input" type="number" step="0.0001" min="0" max="100" name="apwcsPercent" [(ngModel)]="d.apwcsPercent"></label>
          <div class="flex flex-col justify-end gap-1 text-sm">
            <label class="flex items-center gap-2"><input type="checkbox" name="exemptFromZimdef" [(ngModel)]="d.exemptFromZimdef"> Exempt from ZIMDEF</label>
            <label class="flex items-center gap-2"><input type="checkbox" name="exemptFromStandardsLevy" [(ngModel)]="d.exemptFromStandardsLevy"> Exempt from the standards levy</label>
          </div>
          @if (canEdit()) { <div class="flex justify-end sm:col-span-2"><button class="btn" [disabled]="state.busy()">Save</button></div> }
        </fieldset>
      </form>
    }
  `,
})
export class CompanyDetailsComponent {
  private api = inject(Api);
  readonly canEdit = input(false);
  readonly state = new PageState();
  readonly data = signal<CompanySettings | null>(null);

  constructor() { void this.state.run(async () => this.data.set(await this.api.get<CompanySettings>('setup/company'))); }

  async save(d: CompanySettings): Promise<void> {
    await this.state.run(async () => this.data.set(await this.api.put<CompanySettings>('setup/company', { ...d, apwcsPercent: d.apwcsPercent || 0 })), 'Saved.');
  }
}
