import { Component, input, linkedSignal, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EMPLOYMENT, EmployeeData, EmployeeOptions, GENDERS, MARITAL } from '../../core/payroll.models';

interface Choice { id: string; name: string; isActive: boolean }

@Component({
  selector: 'app-details-tab',
  imports: [FormsModule],
  template: `
    @if (form(); as f) {
      <form (ngSubmit)="submit(f)">
        <fieldset class="space-y-4" [disabled]="!canEdit()">
          <div class="card grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            <h2 class="font-semibold sm:col-span-2 xl:col-span-3">Personal</h2>
            <label><span class="label">Employee number</span><input class="input" name="employeeNumber" [(ngModel)]="f.employeeNumber" maxlength="30" placeholder="Leave empty to number automatically"></label>
            <label><span class="label">Title</span><input class="input" name="title" [(ngModel)]="f.title" maxlength="20"></label>
            <label><span class="label">First name</span><input class="input" name="firstName" [(ngModel)]="f.firstName" maxlength="100" required></label>
            <label><span class="label">Middle name</span><input class="input" name="middleName" [(ngModel)]="f.middleName" maxlength="100"></label>
            <label><span class="label">Surname</span><input class="input" name="surname" [(ngModel)]="f.surname" maxlength="100" required></label>
            <label><span class="label">National ID</span><input class="input" name="nationalId" [(ngModel)]="f.nationalId" maxlength="50"></label>
            <label><span class="label">Gender</span>
              <select class="input" name="gender" [(ngModel)]="f.gender">@for (x of genders; track x) { <option [value]="x">{{ x }}</option> }</select></label>
            <label><span class="label">Date of birth</span><input class="input" type="date" name="dateOfBirth" [(ngModel)]="f.dateOfBirth"></label>
            <label><span class="label">Marital status</span>
              <select class="input" name="maritalStatus" [(ngModel)]="f.maritalStatus">@for (x of marital; track x) { <option [value]="x">{{ x }}</option> }</select></label>
            <label><span class="label">Email</span><input class="input" type="email" name="email" [(ngModel)]="f.email" maxlength="200"></label>
            <label><span class="label">Phone</span><input class="input" name="phone" [(ngModel)]="f.phone" maxlength="50"></label>
            <label><span class="label">Address</span><input class="input" name="address" [(ngModel)]="f.address" maxlength="500"></label>
          </div>

          <div class="card grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            <h2 class="font-semibold sm:col-span-2 xl:col-span-3">Job</h2>
            <label><span class="label">Pay group</span>
              <select class="input" name="payGroupId" [(ngModel)]="f.payGroupId" required>
                @for (g of choices(options().payGroups, f.payGroupId); track g.id) { <option [value]="g.id">{{ g.name }}</option> }
              </select>
            </label>
            <label><span class="label">Employment type</span>
              <select class="input" name="employmentType" [(ngModel)]="f.employmentType">@for (x of employment; track x) { <option [value]="x">{{ x }}</option> }</select></label>
            <label><span class="label">Hire date</span><input class="input" type="date" name="hireDate" [(ngModel)]="f.hireDate" required></label>
            <label><span class="label">Contract ends</span><input class="input" type="date" name="contractEndDate" [(ngModel)]="f.contractEndDate"></label>
            <label><span class="label">Branch</span>
              <select class="input" name="branchId" [(ngModel)]="f.branchId"><option [ngValue]="null">None</option>
                @for (x of choices(options().branches, f.branchId); track x.id) { <option [ngValue]="x.id">{{ x.name }}</option> }</select></label>
            <label><span class="label">Department</span>
              <select class="input" name="departmentId" [(ngModel)]="f.departmentId"><option [ngValue]="null">None</option>
                @for (x of choices(options().departments, f.departmentId); track x.id) { <option [ngValue]="x.id">{{ x.name }}</option> }</select></label>
            <label><span class="label">Cost centre</span>
              <select class="input" name="costCentreId" [(ngModel)]="f.costCentreId"><option [ngValue]="null">None</option>
                @for (x of choices(options().costCentres, f.costCentreId); track x.id) { <option [ngValue]="x.id">{{ x.name }}</option> }</select></label>
            <label><span class="label">Grade</span>
              <select class="input" name="gradeId" [(ngModel)]="f.gradeId"><option [ngValue]="null">None</option>
                @for (x of choices(options().grades, f.gradeId); track x.id) { <option [ngValue]="x.id">{{ x.name }}</option> }</select></label>
            <label><span class="label">Job title</span>
              <select class="input" name="jobTitleId" [(ngModel)]="f.jobTitleId"><option [ngValue]="null">None</option>
                @for (x of choices(options().jobTitles, f.jobTitleId); track x.id) { <option [ngValue]="x.id">{{ x.name }}</option> }</select></label>
            <label><span class="label">NEC or union</span>
              <select class="input" name="labourBodyId" [(ngModel)]="f.labourBodyId"><option [ngValue]="null">None</option>
                @for (x of choices(options().labourBodies, f.labourBodyId); track x.id) { <option [ngValue]="x.id">{{ x.name }}</option> }</select></label>
            <label><span class="label">Employment ended on</span><input class="input" type="date" name="terminationDate" [(ngModel)]="f.terminationDate"></label>
            @if (f.terminationDate) {
              <label><span class="label">Reason</span><input class="input" name="terminationReason" [(ngModel)]="f.terminationReason" maxlength="300"></label>
            }
          </div>

          <div class="card grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
            <h2 class="font-semibold sm:col-span-2 xl:col-span-3">Statutory</h2>
            <label><span class="label">Tax number (TIN)</span><input class="input" name="taxNumber" [(ngModel)]="f.taxNumber" maxlength="50"></label>
            <label><span class="label">NSSA number</span><input class="input" name="nssaNumber" [(ngModel)]="f.nssaNumber" maxlength="50"></label>
            <div class="flex items-center gap-4 text-sm">
              <label class="flex items-center gap-2"><input type="checkbox" name="isDisabled" [(ngModel)]="f.isDisabled"> Disabled</label>
              <label class="flex items-center gap-2"><input type="checkbox" name="isBlind" [(ngModel)]="f.isBlind"> Blind</label>
            </div>
          </div>
          @if (canEdit()) {
            <div class="flex justify-end"><button class="btn" [disabled]="busy() || !f.firstName || !f.surname || !f.payGroupId || !f.hireDate">Save employee</button></div>
          }
        </fieldset>
      </form>
    }
  `,
})
export class DetailsTabComponent {
  readonly data = input.required<EmployeeData>();
  readonly options = input.required<EmployeeOptions>();
  readonly canEdit = input(false);
  readonly busy = input(false);
  readonly save = output<EmployeeData>();
  readonly form = linkedSignal(() => ({ ...this.data() }));
  readonly genders = GENDERS;
  readonly marital = MARITAL;
  readonly employment = EMPLOYMENT;

  /** Active entries, plus the one already chosen even if it has since been switched off. */
  choices<T extends Choice>(items: T[], chosen: string | null): T[] { return items.filter(i => i.isActive || i.id === chosen); }

  /** Empty date inputs mean "no date". */
  submit(f: EmployeeData): void {
    this.save.emit({
      ...f, dateOfBirth: f.dateOfBirth || null, contractEndDate: f.contractEndDate || null, terminationDate: f.terminationDate || null,
    });
  }
}
