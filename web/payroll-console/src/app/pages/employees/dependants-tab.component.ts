import { Component, inject, input, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../../core/api.service';
import { Dependant } from '../../core/payroll.models';
import { MessagesComponent } from '../../shared/messages.component';
import { PageState } from '../../shared/page';

@Component({
  selector: 'app-dependants-tab',
  imports: [FormsModule, MessagesComponent],
  template: `
    <app-messages [state]="state" />
    <form class="card" (ngSubmit)="save()">
      <div class="mb-3 flex items-center justify-between">
        <h2 class="font-semibold">Dependants</h2>
        @if (canEdit()) { <button type="button" class="btn-light" (click)="add()">Add dependant</button> }
      </div>
      <fieldset [disabled]="!canEdit()" class="space-y-3">
        @for (d of list(); track $index; let i = $index) {
          <div class="grid gap-3 sm:grid-cols-[2fr_1fr_1fr_auto]">
            <label><span class="label">Name</span><input class="input" [name]="'name' + i" [(ngModel)]="d.name" maxlength="200" required></label>
            <label><span class="label">Relationship</span><input class="input" [name]="'relationship' + i" [(ngModel)]="d.relationship" maxlength="50" required></label>
            <label><span class="label">Date of birth</span><input class="input" type="date" [name]="'dateOfBirth' + i" [(ngModel)]="d.dateOfBirth"></label>
            @if (canEdit()) { <div class="flex items-end"><button type="button" class="btn-light" (click)="remove(i)">Remove</button></div> }
          </div>
        } @empty { <p class="text-sm muted">No dependants recorded.</p> }
      </fieldset>
      @if (canEdit()) { <div class="mt-4 flex justify-end"><button class="btn" [disabled]="state.busy() || !loaded()">Save dependants</button></div> }
    </form>
  `,
})
export class DependantsTabComponent implements OnInit {
  private api = inject(Api);
  readonly employeeId = input.required<string>();
  readonly canEdit = input(false);
  readonly state = new PageState();
  readonly list = signal<Dependant[]>([]);
  readonly loaded = signal(false);

  ngOnInit(): void {
    void this.state.run(async () => {
      this.list.set(await this.api.get<Dependant[]>(this.url()));
      this.loaded.set(true);
    });
  }

  add(): void { this.list.update(l => [...l, { name: '', relationship: '', dateOfBirth: null }]); }
  remove(index: number): void { this.list.update(l => l.filter((_, i) => i !== index)); }

  async save(): Promise<void> {
    const body = this.list().map(d => ({ ...d, dateOfBirth: d.dateOfBirth || null }));
    await this.state.run(async () => this.list.set(await this.api.put<Dependant[]>(this.url(), body)), 'Dependants saved.');
  }

  private url(): string { return `employees/${this.employeeId()}/dependants`; }
}
