import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';

/** The server answers failures as problem details; show its title. */
export function errorText(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 0) return 'The server cannot be reached.';
    if (e.status === 429) return 'Too many attempts. Wait a minute and try again.';
    const errors = e.error?.errors as Record<string, string[]> | undefined;
    if (errors) return Object.values(errors).flat().join(' ');
    return e.error?.title ?? `The request failed (${e.status}).`;
  }
  return 'Something went wrong.';
}

/** Server times are UTC; some arrive without the marker. */
export function utc(value: string): string {
  return /Z|[+-]\d\d:\d\d$/.test(value) ? value : value + 'Z';
}

/** Loading, error and success state shared by the pages. */
export class PageState {
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  /** Runs the work; returns false when it failed (the error is shown on the page). */
  async run(work: () => Promise<unknown>, done = ''): Promise<boolean> {
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      await work();
      this.message.set(done);
      return true;
    } catch (e) {
      this.error.set(errorText(e));
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
