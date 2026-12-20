import { HttpErrorResponse } from '@angular/common/http';

export function apiErrorMessage(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse)) return fallback;
  if (error.status === 0) return 'The service could not be reached. Check the connection and try again.';
  if (error.status === 401) return 'Your session is no longer valid. Sign in again.';
  if (error.status === 403) return 'You do not have permission to perform this action, or your current organization access is inactive.';

  const body: unknown = error.error;
  if (isRecord(body)) {
    if (typeof body['detail'] === 'string' && body['detail'].trim()) return body['detail'];
    if (typeof body['message'] === 'string' && body['message'].trim()) return body['message'];
    const errors = body['errors'];
    if (isRecord(errors)) {
      const messages = Object.values(errors)
        .flatMap(value => Array.isArray(value) ? value : [value])
        .filter((value): value is string => typeof value === 'string' && value.trim().length > 0);
      if (messages.length) return messages.join(' ');
    }
  }
  return fallback;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}
