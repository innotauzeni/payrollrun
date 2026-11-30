import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Api } from './api.service';
import { AuthService } from './auth.service';
import { CompanyService } from './company.service';

/** A company's name and colours. Missing values mean the built-in ones. */
export interface Look {
  systemName?: string | null; primaryColor?: string | null; sidebarBackground?: string | null; sidebarText?: string | null;
  sidebarActiveBackground?: string | null; sidebarActiveText?: string | null; topbarBackground?: string | null;
  topbarText?: string | null; payslipMessage?: string | null;
}

export type ColourKey = 'primaryColor' | 'sidebarBackground' | 'sidebarText' | 'sidebarActiveBackground' | 'sidebarActiveText' | 'topbarBackground' | 'topbarText';

export const DEFAULT_COLOURS: Record<ColourKey, string> = {
  primaryColor: '#0f766e', sidebarBackground: '#042f2e', sidebarText: '#f0fdfa', sidebarActiveBackground: '#14b8a6',
  sidebarActiveText: '#042f2e', topbarBackground: '#ffffff', topbarText: '#0f172a',
};

const KEY = 'payroll.look';
const isColour = (v: unknown): v is string => typeof v === 'string' && /^#[0-9a-fA-F]{6}$/.test(v);

/** The style rules for a look. Only well-formed colours are ever written. */
export function styleFor(look: Look | null): string {
  if (!look) return '';
  const rules: string[] = [];
  const side = ([['--side-bg', look.sidebarBackground], ['--side-text', look.sidebarText], ['--side-active-bg', look.sidebarActiveBackground],
    ['--side-active-text', look.sidebarActiveText]] as const).filter(([, v]) => isColour(v)).map(([name, v]) => `${name}:${v}`);
  if (side.length) rules.push(`:root{${side.join(';')}}`);

  // the whole scale is rebuilt from the main colour
  const main = look.primaryColor;
  if (isColour(main)) {
    const mix = (amount: number, other: string) => `color-mix(in oklab, ${main} ${amount}%, ${other})`;
    const scale = [['50', mix(7, '#fff')], ['100', mix(18, '#fff')], ['200', mix(34, '#fff')], ['300', mix(52, '#fff')], ['400', mix(68, '#fff')],
      ['500', mix(82, '#fff')], ['600', mix(92, '#fff')], ['700', main], ['800', mix(85, '#000')], ['900', mix(70, '#000')], ['950', mix(48, '#000')]];
    rules.push(`:root{${scale.map(([step, v]) => `--color-brand-${step}:${v}`).join(';')}}`);
  }
  if (isColour(look.topbarBackground)) rules.push(`.topbar{background-color:${look.topbarBackground}!important}`);
  if (isColour(look.topbarText)) rules.push(`.topbar .topbar-ink,.topbar .icon-btn{color:${look.topbarText}!important}`);
  return rules.join('\n');
}

/** Applies the look that belongs to the signed-in company, and remembers it so the next visit starts in the same colours. */
@Injectable({ providedIn: 'root' })
export class AppearanceService {
  private api = inject(Api);
  private auth = inject(AuthService);
  private company = inject(CompanyService);
  readonly look = signal<Look | null>(this.saved());
  readonly systemName = computed(() => this.look()?.systemName || 'Payroll');
  private style = document.head.appendChild(document.createElement('style'));

  constructor() {
    this.paint(this.look());
    const who = computed(() => `${this.auth.user()?.id ?? ''}|${this.company.key()}`);
    effect(() => {
      who();
      untracked(() => {
        const user = this.auth.user();
        if (user && !user.mustChangePassword) void this.refresh();
      });
    });
  }

  async refresh(): Promise<void> {
    try { this.use(await this.api.get<Look>('settings/appearance')); } catch { /* keep what is shown */ }
  }

  use(look: Look): void {
    this.look.set(look);
    this.paint(look);
    try { localStorage.setItem(KEY, JSON.stringify(look)); } catch { /* storage blocked */ }
  }

  /** Shows colours while they are being chosen, without keeping them. */
  preview(look: Look): void { this.style.textContent = styleFor(look); }
  restore(): void { this.paint(this.look()); }

  private paint(look: Look | null): void {
    this.style.textContent = styleFor(look);
    document.title = look?.systemName || 'Payroll';
  }

  private saved(): Look | null {
    try { return JSON.parse(localStorage.getItem(KEY) ?? 'null'); } catch { return null; }
  }
}
