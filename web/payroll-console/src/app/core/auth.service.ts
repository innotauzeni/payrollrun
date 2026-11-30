import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { Observable, finalize, firstValueFrom, shareReplay, tap } from 'rxjs';
import { AuthResult, Me } from './models';

const KEY = 'payroll.session';

/** The session lives in sessionStorage: it ends when the browser tab is closed. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private http = inject(HttpClient);
  private router = inject(Router);
  private session = signal<AuthResult | null>(this.read());
  private refreshing: Observable<AuthResult> | null = null;

  readonly user = computed<Me | null>(() => this.session()?.user ?? null);
  get accessToken(): string | null { return this.session()?.accessToken ?? null; }

  can(permission: string): boolean { return this.user()?.permissions.includes(permission) ?? false; }

  /** identifier is an email or a username. */
  async login(identifier: string, password: string): Promise<void> {
    this.store(await firstValueFrom(this.http.post<AuthResult>('/api/v1/auth/login', { identifier, password })));
  }

  async updateProfile(profile: { name: string; surname: string; email: string; userName: string; phone: string; currentPassword: string }): Promise<void> {
    this.store(await firstValueFrom(this.http.put<AuthResult>('/api/v1/auth/profile', profile)));
  }

  async changePassword(currentPassword: string, newPassword: string): Promise<void> {
    this.store(await firstValueFrom(this.http.post<AuthResult>('/api/v1/auth/change-password', { currentPassword, newPassword })));
  }

  /** Re-reads permissions and menus, which may have changed since sign-in. */
  async reload(): Promise<void> {
    const me = await firstValueFrom(this.http.get<Me>('/api/v1/auth/me'));
    const current = this.session();
    if (current) this.store({ ...current, user: me });
  }

  /** One refresh at a time: a refresh token may be used only once. */
  refresh(): Observable<AuthResult> {
    return this.refreshing ??= this.http.post<AuthResult>('/api/v1/auth/refresh', { refreshToken: this.session()?.refreshToken ?? '' }).pipe(
      tap(result => this.store(result)),
      finalize(() => this.refreshing = null),
      shareReplay(1),
    );
  }

  logout(): void {
    const refreshToken = this.session()?.refreshToken;
    if (refreshToken) this.http.post('/api/v1/auth/logout', { refreshToken }).subscribe({ error: () => {} });
    this.clear();
  }

  clear(): void {
    this.store(null);
    void this.router.navigateByUrl('/login');
  }

  private store(value: AuthResult | null): void {
    this.session.set(value);
    try {
      if (value) sessionStorage.setItem(KEY, JSON.stringify(value));
      else sessionStorage.removeItem(KEY);
    } catch { /* storage blocked */ }
  }

  private read(): AuthResult | null {
    try { return JSON.parse(sessionStorage.getItem(KEY) ?? 'null'); } catch { return null; }
  }
}
