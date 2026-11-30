import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';
import { CompanyService } from './company.service';

const NO_TOKEN = ['/api/v1/auth/login', '/api/v1/auth/refresh', '/api/v1/auth/logout'];

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const company = inject(CompanyService);
  if (NO_TOKEN.includes(req.url)) return next(req);
  // a platform operator names the company being worked on; a user of several companies names theirs separately
  const chosen = company.id();
  const working = company.working();
  const withToken = (r: HttpRequest<unknown>) => auth.accessToken
    ? r.clone({ setHeaders: { Authorization: `Bearer ${auth.accessToken}`, ...(chosen ? { 'X-Company-Id': chosen } : {}), ...(working ? { 'X-Working-Company': working } : {}) } })
    : r;

  return next(withToken(req)).pipe(catchError((error: HttpErrorResponse) => {
    if (error.status !== 401) return throwError(() => error);
    // the access token expired: get a new one once, then repeat the request
    return auth.refresh().pipe(
      catchError(refreshError => { auth.clear(); return throwError(() => refreshError); }),
      switchMap(() => next(withToken(req))),
    );
  }));
};
