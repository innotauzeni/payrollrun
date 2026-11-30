import { Injectable, signal } from '@angular/core';

const KEY = 'payroll.theme';

/** Light or dark. The device's setting is followed until the person chooses; the choice is remembered in this browser. */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  readonly dark = signal(this.initial());

  constructor() { this.apply(); }

  toggle(): void {
    this.dark.update(d => !d);
    this.apply();
    try { localStorage.setItem(KEY, this.dark() ? 'dark' : 'light'); } catch { /* storage blocked */ }
  }

  private apply(): void { document.documentElement.classList.toggle('dark', this.dark()); }

  private initial(): boolean {
    try {
      const saved = localStorage.getItem(KEY);
      if (saved) return saved === 'dark';
    } catch { /* storage blocked */ }
    return window.matchMedia('(prefers-color-scheme: dark)').matches;
  }
}
