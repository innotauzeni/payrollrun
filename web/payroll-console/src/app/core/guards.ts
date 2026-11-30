import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = (_route, state) => {
  const user = inject(AuthService).user();
  const router = inject(Router);
  if (!user) return router.parseUrl('/login');
  if (user.mustChangePassword && state.url !== '/change-password') return router.parseUrl('/change-password');
  return true;
};

export const guestGuard: CanActivateFn = () => inject(AuthService).user() ? inject(Router).parseUrl('/') : true;

/** The first page this person has: the dashboard for staff of the office, their own overview for employees. */
export const homeGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const home = auth.can('dashboard.view') ? '/dashboard' : auth.can('self.service') ? '/me' : '/profile';
  return inject(Router).parseUrl(home);
};

export const permissionGuard: CanActivateFn = route =>
  inject(AuthService).can(route.data['permission']) ? true : inject(Router).parseUrl('/forbidden');
