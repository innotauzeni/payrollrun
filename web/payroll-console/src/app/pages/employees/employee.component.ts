import { Component, inject, input, OnInit, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { Employee, EmployeeData, EmployeeOptions } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';
import { AccountsTabComponent } from './accounts-tab.component';
import { DependantsTabComponent } from './dependants-tab.component';
import { DetailsTabComponent } from './details-tab.component';
import { HistoryTabComponent } from './history-tab.component';
import { PayTabComponent } from './pay-tab.component';
import { CalculateTabComponent } from './calculate-tab.component';
import { AccessTabComponent } from './access-tab.component';

function blank(): EmployeeData {
  return {
    employeeNumber: '', title: null, firstName: '', middleName: null, surname: '', nationalId: null, gender: 'Unspecified', dateOfBirth: null,
    maritalStatus: 'Unspecified', email: null, phone: null, address: null, taxNumber: null, nssaNumber: null, isDisabled: false, isBlind: false,
    payGroupId: '', branchId: null, departmentId: null, costCentreId: null, gradeId: null, jobTitleId: null, labourBodyId: null,
    employmentType: 'Permanent', hireDate: '', contractEndDate: null, terminationDate: null, terminationReason: null,
  };
}

@Component({
  selector: 'app-employee',
  imports: [RouterLink, MessagesComponent, DetailsTabComponent, PayTabComponent, CalculateTabComponent, AccessTabComponent, AccountsTabComponent, DependantsTabComponent, HistoryTabComponent],
  template: `
    <a routerLink="/employees" class="text-sm muted hover:underline">Back to employees</a>
    <h1 class="mt-1 mb-4 text-xl font-semibold">{{ title() }}</h1>
    <app-messages [state]="state" />

    @if (employeeId()) {
      <div class="mb-4 flex flex-wrap gap-2">
        @for (t of tabs; track t) {
          <button type="button" [class.btn]="tab() === t" [class.btn-light]="tab() !== t" (click)="tab.set(t)">{{ t }}</button>
        }
      </div>
    }

    @if (options(); as o) {
      @switch (tab()) {
        @case ('Details') {
          @if (data(); as d) { <app-details-tab [data]="d" [options]="o" [canEdit]="canEdit" [busy]="state.busy()" (save)="save($event)" /> }
        }
        @case ('Pay') { <app-pay-tab [employeeId]="employeeId()!" [options]="o" /> }
        @case ('Calculate') { <app-calculate-tab [employeeId]="employeeId()!" [options]="o" [payGroupId]="data()!.payGroupId" /> }
        @case ('Bank accounts') { <app-accounts-tab [employeeId]="employeeId()!" [options]="o" /> }
        @case ('Dependants') { <app-dependants-tab [employeeId]="employeeId()!" [canEdit]="canEdit" /> }
        @case ('Self-service') { <app-access-tab [employeeId]="employeeId()!" [email]="data()?.email ?? ''" /> }
        @case ('History') { <app-history-tab [employeeId]="employeeId()!" /> }
      }
    }
  `,
})
export class EmployeeComponent implements OnInit {
  private api = inject(Api);
  private router = inject(Router);
  private auth = inject(AuthService);
  /** The route parameter: an employee id, or "new". */
  readonly id = input.required<string>();
  readonly canEdit = this.auth.can('employees.manage');
  readonly tabs = ['Details', ...(this.auth.can('pay.view') ? ['Pay', 'Calculate', 'Bank accounts'] : []), 'Dependants', 'History', ...(this.auth.can('employees.manage') && this.auth.can('pay.view') ? ['Self-service'] : [])];
  readonly tab = signal('Details');
  readonly employeeId = signal<string | null>(null);
  readonly options = signal<EmployeeOptions | null>(null);
  readonly data = signal<EmployeeData | null>(null);
  readonly title = signal('Employee');
  readonly state = new PageState();

  ngOnInit(): void {
    void this.state.run(async () => {
      this.options.set(await this.api.get<EmployeeOptions>('employees/options'));
      if (this.id() === 'new') {
        this.title.set('New employee');
        this.data.set(blank());
      } else this.show(await this.api.get<Employee>(`employees/${this.id()}`));
    });
  }

  async save(data: EmployeeData): Promise<void> {
    const id = this.employeeId();
    let created = '';
    const ok = await this.state.run(async () => {
      const saved = id ? await this.api.put<Employee>(`employees/${id}`, data) : await this.api.post<Employee>('employees', data);
      this.show(saved);
      if (!id) created = saved.id;
    }, id ? 'Employee saved.' : 'Employee added. Now add pay and bank details.');
    // keep this page and its message; only the address changes
    if (ok && created) await this.router.navigate(['/employees', created], { replaceUrl: true });
  }

  private show(e: Employee): void {
    this.employeeId.set(e.id);
    this.data.set(e.data);
    this.title.set(`${e.data.employeeNumber} — ${e.data.firstName} ${e.data.surname}`);
  }
}
