import { Component, HostListener, Injectable, inject, signal } from '@angular/core';
import { IconComponent } from './icon.component';

interface Question { message: string; confirmLabel: string; danger: boolean; answer: (yes: boolean) => void }

/** Asks "are you sure?" inside the app. */
@Injectable({ providedIn: 'root' })
export class DialogService {
  readonly question = signal<Question | null>(null);

  confirm(message: string, confirmLabel = 'Confirm'): Promise<boolean> {
    this.question()?.answer(false);
    const danger = /delete|suspend|close this|discard|remove/i.test(`${message} ${confirmLabel}`);
    return new Promise(resolve => this.question.set({ message, confirmLabel, danger, answer: yes => { this.question.set(null); resolve(yes); } }));
  }
}

@Component({
  selector: 'app-dialog',
  imports: [IconComponent],
  template: `
    @if (dialog.question(); as q) {
      <div class="anim-fade fixed inset-0 z-[70] flex items-end justify-center bg-slate-950/50 p-4 backdrop-blur-sm sm:items-center" (click)="q.answer(false)">
        <div class="anim-pop w-full max-w-md rounded-3xl bg-white p-6 shadow-2xl dark:bg-slate-900" role="alertdialog" aria-modal="true" [attr.aria-label]="q.message" (click)="$event.stopPropagation()">
          <div class="flex gap-4">
            <span class="flex h-11 w-11 shrink-0 items-center justify-center rounded-full"
                  [class]="q.danger ? 'bg-red-100 text-red-600 dark:bg-red-950 dark:text-red-300' : 'bg-brand-100 text-brand-700 dark:bg-brand-900/60 dark:text-brand-200'">
              <app-icon [name]="q.danger ? 'alert' : 'check'" [size]="22" />
            </span>
            <div><h2 class="font-semibold">Please confirm</h2><p class="mt-1 text-sm muted">{{ q.message }}</p></div>
          </div>
          <div class="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
            <button type="button" class="btn-light" data-dialog="cancel" (click)="q.answer(false)">Cancel</button>
            <button type="button" class="btn" data-dialog="confirm" [class.!bg-red-600]="q.danger" (click)="q.answer(true)">{{ q.confirmLabel }}</button>
          </div>
        </div>
      </div>
    }
  `,
})
export class DialogComponent {
  readonly dialog = inject(DialogService);

  @HostListener('document:keydown.escape')
  escape(): void { this.dialog.question()?.answer(false); }
}
