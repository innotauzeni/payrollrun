import { Component, inject } from '@angular/core';
import { Api } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Branch, Company } from '../core/models';
import { PageHeaderComponent } from '../shared/page-header.component';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

@Component({
  selector: 'app-branches',
  imports: [PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Branches" icon="building" subtitle="Sites, depots and offices" />
    <app-resource-list [config]="config" />
  `,
})
export class BranchesComponent {
  private api = inject(Api);
  private auth = inject(AuthService);
  private platform = !this.auth.user()?.clientId;
  private manage = this.auth.can('branches.manage');
  private companies: Company[] = [];
  private company = (id: string) => this.companies.find(c => c.id === id)?.name ?? '';

  readonly config: Resource<Branch> = {
    singular: 'Branch',
    load: async () => {
      if (this.platform && this.auth.can('clients.manage')) this.companies = await this.api.get<Company[]>('clients');
      return this.api.get<Branch[]>('branches');
    },
    id: b => b.id,
    title: b => b.name,
    subtitle: b => b.code,
    active: b => b.isActive,
    tags: b => [b.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Inactive', tone: 'badge-off' }],
    columns: [
      ...(this.platform ? [{ label: 'Company', value: (b: Branch) => this.company(b.clientId) }] : []),
      { label: 'Address', value: b => b.address ?? '' },
      { label: 'Phone', value: b => b.phone ?? '' },
      { label: 'Status', value: b => b.isActive ? 'Active' : 'Inactive' },
    ],
    details: b => [['Code', b.code], ['Name', b.name], ...(this.platform ? [['Company', this.company(b.clientId)] as [string, string]] : []),
      ['Address', b.address ?? ''], ['Phone', b.phone ?? ''], ['Status', b.isActive ? 'Active' : 'Inactive']],
    fields: [
      { key: 'clientId', label: 'Company', type: 'select', required: true, wide: true, show: (_, editing) => this.platform && !editing,
        options: () => this.companies.map(c => ({ value: c.id, label: c.name })) },
      { key: 'code', label: 'Code', required: true, max: 20 },
      { key: 'name', label: 'Name', required: true, max: 200 },
      { key: 'address', label: 'Address', type: 'textarea', wide: true, max: 500 },
      { key: 'phone', label: 'Phone', max: 50 },
      { key: 'isActive', label: 'Active', type: 'checkbox' },
    ],
    model: b => ({ clientId: b?.clientId ?? '', code: b?.code ?? '', name: b?.name ?? '', address: b?.address ?? '', phone: b?.phone ?? '', isActive: b?.isActive ?? true }),
    save: (m, b) => b ? this.api.put(`branches/${b.id}`, { ...m, clientId: null }) : this.api.post('branches', { ...m, clientId: m['clientId'] || null }),
    remove: b => this.api.delete(`branches/${b.id}`),
    canCreate: this.manage,
    canEdit: () => this.manage,
    canDelete: () => this.manage,
  };
}
