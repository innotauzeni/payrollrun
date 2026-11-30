import { Component, input, output } from '@angular/core';
import { IconComponent } from './icon.component';

/** A panel that slides over the page from the right; the whole screen on a phone. */
@Component({
  selector: 'app-drawer',
  imports: [IconComponent],
  template: `
    <div class="anim-fade fixed inset-0 z-50 flex justify-end bg-slate-950/50 backdrop-blur-sm" (click)="closed.emit()">
      <aside class="anim-slide flex h-full w-full flex-col bg-white shadow-2xl sm:max-w-xl sm:rounded-l-3xl dark:bg-slate-900" role="dialog" aria-modal="true" [attr.aria-label]="heading()" (click)="$event.stopPropagation()">
        <header class="flex items-start gap-3 border-b border-slate-100 px-6 py-5 dark:border-slate-800">
          <div class="min-w-0 flex-1">
            <h2 class="truncate text-xl font-bold">{{ heading() }}</h2>
            @if (subtitle()) { <p class="truncate text-sm muted">{{ subtitle() }}</p> }
          </div>
          <button type="button" class="icon-btn" aria-label="Close" (click)="closed.emit()"><app-icon name="close" /></button>
        </header>
        <div class="min-h-0 flex-1 overflow-y-auto p-6"><ng-content /></div>
        <footer class="panel flex flex-wrap justify-end gap-2 border-t border-slate-100 px-6 py-4 empty:hidden sm:rounded-bl-3xl dark:border-slate-800"><ng-content select="[footer]" /></footer>
      </aside>
    </div>
  `,
})
export class DrawerComponent {
  readonly heading = input.required<string>();
  readonly subtitle = input('');
  readonly closed = output<void>();
}
