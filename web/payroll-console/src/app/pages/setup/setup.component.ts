import { Component, inject, signal } from '@angular/core';
import { AuthService } from '../../core/auth.service';
import { CompanyDetailsComponent } from './company-details.component';
import { CurrenciesComponent } from './currencies.component';
import { ListsComponent } from './lists.component';
import { PayGroupsComponent } from './pay-groups.component';

const TABS = ['Registration numbers', 'Pay groups and periods', 'Currencies and rates', 'Lists'] as const;
import { PageHeaderComponent } from '../../shared/page-header.component';

@Component({
  selector: 'app-setup',
  imports: [PageHeaderComponent, CompanyDetailsComponent, PayGroupsComponent, CurrenciesComponent, ListsComponent],
  template: `
    <app-page-header heading="Company setup" icon="settings" subtitle="Registration, pay calendar, currencies and lists"></app-page-header>
    <div class="mb-4 flex flex-wrap gap-2">
      @for (t of tabs; track t) {
        <button type="button" [class.btn]="tab() === t" [class.btn-light]="tab() !== t" (click)="tab.set(t)">{{ t }}</button>
      }
    </div>
    @switch (tab()) {
      @case ('Registration numbers') { <app-company-details [canEdit]="canEdit" /> }
      @case ('Pay groups and periods') { <app-pay-groups [canEdit]="canEdit" /> }
      @case ('Currencies and rates') { <app-currencies [canEdit]="canEdit" /> }
      @case ('Lists') { <app-lists [canEdit]="canEdit" /> }
    }
  `,
})
export class SetupComponent {
  readonly tabs = TABS;
  readonly tab = signal<(typeof TABS)[number]>('Registration numbers');
  readonly canEdit = inject(AuthService).can('setup.manage');
}
