import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="top">
      <div class="brand">Company <span>Angular</span></div>
      <nav>
        <a routerLink="/employees" routerLinkActive="active">Employees</a>
        <a routerLink="/departments" routerLinkActive="active">Departments</a>
        <a routerLink="/reports" routerLinkActive="active">Reports</a>
      </nav>
    </header>
    <router-outlet />
  `,
})
export class AppComponent {}
