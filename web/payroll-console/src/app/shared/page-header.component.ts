import { Component, input } from '@angular/core';
import { IconComponent } from './icon.component';

/** The title row of a page; buttons go inside the element. */
@Component({
  selector: 'app-page-header',
  imports: [IconComponent],
  host: { class: 'anim-rise mb-6 flex flex-wrap items-center gap-4' },
  template: `
    <span class="icon-tile"><app-icon [name]="icon()" [size]="22" /></span>
    <div class="min-w-0 flex-1">
      <h1 class="text-2xl font-bold">{{ heading() }}</h1>
      @if (subtitle()) { <p class="text-sm muted">{{ subtitle() }}</p> }
    </div>
    <div class="flex flex-wrap gap-2"><ng-content /></div>
  `,
})
export class PageHeaderComponent {
  readonly heading = input.required<string>();
  readonly subtitle = input('');
  readonly icon = input('list');
}
