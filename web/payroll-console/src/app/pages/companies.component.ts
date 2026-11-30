import { Component, inject, viewChild } from '@angular/core';
import { Api } from '../core/api.service';
import { CompanyService } from '../core/company.service';
import { Company } from '../core/models';
import { DialogService } from '../shared/dialog.component';
import { PageHeaderComponent } from '../shared/page-header.component';
import { utc } from '../shared/page';
import { Resource, ResourceListComponent } from '../shared/resource-list.component';

@Component({
  selector: 'app-companies',
  imports: [PageHeaderComponent, ResourceListComponent],
  template: `
    <app-page-header heading="Companies" icon="building" subtitle="Employers on this platform" />
    <app-resource-list [config]="config" />
  `,
})
export class CompaniesComponent {
  private api = inject(Api);
  private picker = inject(CompanyService);
  private dialog = inject(DialogService);
  private list = viewChild.required(ResourceListComponent<Company>);

  readonly config: Resource<Company> = {
    singular: 'Company',
    load: async () => {
      const companies = await this.api.get<Company[]>('clients');
      this.picker.list.set(companies);
      if (this.picker.id() && !companies.some(c => c.id === this.picker.id())) this.picker.choose('');
      return companies;
    },
    id: c => c.id,
    title: c => c.name,
    subtitle: c => c.tradingName ?? c.email ?? '',
    active: c => c.isActive,
    tags: c => [c.isActive ? { text: 'Active', tone: 'badge-on' } : { text: 'Suspended', tone: 'badge-bad' }],
    columns: [
      { label: 'Email', value: c => c.email ?? '' },
      { label: 'Phone', value: c => c.phone ?? '' },
      { label: 'Added', value: c => new Date(utc(c.createdAt)).toLocaleDateString() },
      { label: 'Status', value: c => c.isActive ? 'Active' : 'Suspended' },
    ],
    details: c => [['Company name', c.name], ['Trading name', c.tradingName ?? ''], ['Email', c.email ?? ''], ['Phone', c.phone ?? ''],
      ['Address', c.address ?? ''], ['Status', c.isActive ? 'Active' : 'Suspended'], ['Added', new Date(utc(c.createdAt)).toLocaleString()]],
    fields: [
      { key: 'name', label: 'Company name', required: true, max: 200 },
      { key: 'tradingName', label: 'Trading name', max: 200 },
      { key: 'email', label: 'Email', type: 'email', max: 200 },
      { key: 'phone', label: 'Phone', max: 50 },
      { key: 'address', label: 'Address', type: 'textarea', wide: true, max: 500 },
      { key: 'adminName', label: 'Administrator name', required: true, show: (_, editing) => !editing },
      { key: 'adminSurname', label: 'Administrator surname', required: true, show: (_, editing) => !editing },
      { key: 'adminEmail', label: 'Administrator email', type: 'email', required: true, show: (_, editing) => !editing },
      { key: 'adminPassword', label: 'Temporary password', type: 'password', required: true, show: (_, editing) => !editing, hint: 'Changed at the first sign-in.' },
    ],
    model: c => ({ name: c?.name ?? '', tradingName: c?.tradingName ?? '', email: c?.email ?? '', phone: c?.phone ?? '', address: c?.address ?? '',
      adminName: '', adminSurname: '', adminEmail: '', adminPassword: '' }),
    save: (m, c) => {
      const company = { name: m['name'], tradingName: m['tradingName'], email: m['email'], phone: m['phone'], address: m['address'] };
      return c ? this.api.put(`clients/${c.id}`, company) : this.api.post('clients', {
        company, administrator: { email: m['adminEmail'], name: m['adminName'], surname: m['adminSurname'], temporaryPassword: m['adminPassword'] },
      });
    },
    remove: c => this.api.delete(`clients/${c.id}`),
    canCreate: true,
    actions: [{ label: 'Suspend or activate', icon: 'power', run: c => this.setActive(c) }],
  };

  async setActive(c: Company): Promise<void> {
    const question = c.isActive ? `Suspend ${c.name}? Its users are signed out at once.` : `Activate ${c.name} again?`;
    if (!await this.dialog.confirm(question, c.isActive ? 'Suspend' : 'Activate')) return;
    const list = this.list();
    if (await list.state.run(() => this.api.put(`clients/${c.id}/active`, !c.isActive))) {
      await list.reload();
      list.state.message.set(c.isActive ? 'Company suspended.' : 'Company activated.');
    }
  }
}
