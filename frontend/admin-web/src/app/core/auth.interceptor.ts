import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/v1/')) return next(request);

  const auth = inject(AuthService);
  const authMutationEndpoint = [
    '/api/v1/auth/csrf',
    '/api/v1/auth/login',
    '/api/v1/auth/register',
    '/api/v1/auth/refresh',
    '/api/v1/auth/logout'
  ].some(endpoint => request.url === endpoint || request.url.startsWith(`${endpoint}?`));
  const withCredentials = () => {
    let headers = request.headers;
    const token = auth.accessToken();
    const organizationId = auth.organizationId();
    if (token) headers = headers.set('Authorization', `Bearer ${token}`);
    if (organizationId) headers = headers.set('X-Organization-Id', organizationId);
    return request.clone({ headers, withCredentials: true });
  };

  const response = next(withCredentials());
  if (authMutationEndpoint) return response;

  return response.pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) return throwError(() => error);
      return auth.refreshSession().pipe(
        switchMap(refreshed => refreshed ? next(withCredentials()) : throwError(() => error))
      );
    })
  );
};
