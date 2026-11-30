import { Injectable, inject, signal } from '@angular/core';
import { AuthService } from './auth.service';
import { Company } from './models';

const KEY = 'payroll.company';

/** Which company is being worked on: any for a platform operator, an allowed one for a user of several. */
@Injectable({ providedIn: 'root' })
export class CompanyService {
  private auth = inject(AuthService);
  private chosen = signal<string>(this.read());
  /** The companies an operator can pick from. */
  readonly list = signal<Company[]>([]);

  /** The company to name in requests; empty for company users and when nothing is chosen. */
  id(): string { return this.auth.user()?.clientId ? '' : this.chosen(); }

  /** The other company a user of several has chosen; empty when working in their own. */
  working(): string {
    const user = this.auth.user();
    const chosen = this.chosen();
    return user?.clientId && chosen !== user.clientId && user.companies?.some(c => c.id === chosen) ? chosen : '';
  }

  /** Changes whenever another company is worked on. */
  key(): string { return this.id() || this.working(); }

  /** The name of the company a company user is working in. */
  name(): string {
    const user = this.auth.user();
    return user?.companies?.find(c => c.id === this.working())?.name ?? user?.clientName ?? '';
  }

  choose(id: string): void {
    this.chosen.set(id);
    try { sessionStorage.setItem(KEY, id); } catch { /* storage blocked */ }
  }

  private read(): string {
    try { return sessionStorage.getItem(KEY) ?? ''; } catch { return ''; }
  }
}
