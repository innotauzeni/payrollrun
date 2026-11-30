import { Component, effect, input } from '@angular/core';
import { IconComponent } from './icon.component';
import { PageState } from './page';

/** What just happened, as a floating note. Good news leaves by itself; a problem stays until closed. */
@Component({
  selector: 'app-messages',
  imports: [IconComponent],
  host: { class: 'pointer-events-none fixed inset-x-3 bottom-4 z-[80] flex flex-col items-end gap-2 sm:left-auto sm:right-5 sm:w-[26rem]' },
  template: `
    @if (state().error()) {
      <div class="error anim-slide pointer-events-auto flex w-full items-start gap-3 !py-3 shadow-xl" role="alert">
        <app-icon name="alert" [size]="20" /><span class="min-w-0 flex-1">{{ state().error() }}</span>
        <button type="button" class="cursor-pointer opacity-70 hover:opacity-100" aria-label="Dismiss" (click)="state().error.set('')"><app-icon name="close" [size]="16" /></button>
      </div>
    }
    @if (state().message()) {
      <div class="ok anim-slide pointer-events-auto flex w-full items-start gap-3 !py-3 shadow-xl" role="status">
        <app-icon name="check" [size]="20" /><span class="min-w-0 flex-1">{{ state().message() }}</span>
        <button type="button" class="cursor-pointer opacity-70 hover:opacity-100" aria-label="Dismiss" (click)="state().message.set('')"><app-icon name="close" [size]="16" /></button>
      </div>
    }
  `,
})
export class MessagesComponent {
  readonly state = input.required<PageState>();

  constructor() {
    effect(onCleanup => {
      const state = this.state();
      if (!state.message()) return;
      const timer = setTimeout(() => state.message.set(''), 8000);
      onCleanup(() => clearTimeout(timer));
    });
  }
}
