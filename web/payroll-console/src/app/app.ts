import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ThemeService } from './core/theme.service';
import { AppearanceService } from './core/appearance.service';
import { DialogComponent } from './shared/dialog.component';

@Component({ selector: 'app-root', imports: [RouterOutlet, DialogComponent], template: '<router-outlet /><app-dialog />' })
export class App {
  constructor() {
    inject(ThemeService);
    inject(AppearanceService);
  }
}
