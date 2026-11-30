import { Component, computed, inject, input, signal } from '@angular/core';
import { Api } from '../../core/api.service';
import { Lookup } from '../../core/payroll.models';
import { Resource, ResourceListComponent } from '../../shared/resource-list.component';

const KINDS = [
  { id: 'Departments', label: 'Departments', one: 'Department' }, { id: 'CostCentres', label: 'Cost centres', one: 'Cost centre' },
  { id: 'Grades', label: 'Grades', one: 'Grade' }, { id: 'JobTitles', label: 'Job titles', one: 'Job title' },
  { id: 'LabourBodies', label: 'NEC and unions', one: 'NEC or union' }, { id: 'Banks', label: 'Banks', one: 'Bank' },
];

@Component({
  selector: 'app-lists',
  imports: [ResourceListComponent],
  template: `
    <div class="mb-4 flex gap-2 overflow-x-auto pb-1" role="group" aria-label="Lists">
      @for (k of kinds; track k.id) {
        <button type="button" class="shrink-0" [class.btn]="kind() === k.id" [class.btn-light]="kind() !== k.id" [attr.aria-pressed]="kind() === k.id" (click)="kind.set(k.id)">{{ k.label }}</button>
      }
    </div>
    <!-- rebuilt for each list -->
    @for (c of [config()]; track c.singular) { <app-resource-list [config]="c" /> }
  `,
})
export class ListsComponent {
  private api = inject(Api);
  readonly canEdit = input(false);
  readonly kinds = KINDS;
  readonly kind = signal(KINDS[0].id);

  readonly config = computed<Resource<Lookup>>(() => {
    const kind = this.kind();
    const manage = this.canEdit();
    return {
      singular: KINDS.find(k => k.id === kind)!.one,
      load: () => this.api.get<Lookup[]>(`setup/lists/${kind}`),
      id: i => i.id,
      title: i => i.name,
      subtitle: i => i.code,
      active: i => i.isActive,
      tags: i => [i.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Inactive', tone: 'badge-off' }],
      columns: [{ label: 'Code', value: i => i.code }, { label: 'Status', value: i => i.isActive ? 'Active' : 'Inactive' }],
      details: i => [['Code', i.code], ['Name', i.name], ['Status', i.isActive ? 'Active' : 'Inactive']],
      fields: [
        { key: 'code', label: 'Code', required: true, max: 20 },
        { key: 'name', label: 'Name', required: true, max: 200 },
        { key: 'isActive', label: 'Active', type: 'checkbox' },
      ],
      model: i => ({ code: i?.code ?? '', name: i?.name ?? '', isActive: i?.isActive ?? true }),
      save: (m, i) => i ? this.api.put(`setup/lists/${kind}/${i.id}`, m) : this.api.post(`setup/lists/${kind}`, m),
      remove: i => this.api.delete(`setup/lists/${kind}/${i.id}`),
      canCreate: manage,
      canEdit: () => manage,
      canDelete: () => manage,
    };
  });
}
