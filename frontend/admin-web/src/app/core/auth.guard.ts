import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map } from 'rxjs';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.refreshAuthorization().pipe(
    map(state => {
      if (state === 'ready') return true;
      if (state === 'forbidden') return router.createUrlTree(['/forbidden']);
      if (state === 'unavailable') return router.createUrlTree(['/session-unavailable']);
      return router.createUrlTree(['/login'], { queryParams: { notice: 'session' } });
    })
  );
};

export const adminGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.initializeAuthorization().pipe(
    map(state => {
      if (state === 'ready' && auth.canManageOrganization()) return true;
      if (state === 'unavailable') return router.createUrlTree(['/session-unavailable']);
      if (state === 'anonymous') return router.createUrlTree(['/login'], { queryParams: { notice: 'session' } });
      return router.createUrlTree(['/forbidden']);
    })
  );
};
