import { Component } from '@angular/core';

@Component({
  selector: 'app-forbidden',
  template: '<div class="card max-w-md"><h1 class="text-lg font-semibold">No access</h1><p class="mt-1 text-sm muted">Your role does not include this page.</p></div>',
})
export class ForbiddenComponent {}
