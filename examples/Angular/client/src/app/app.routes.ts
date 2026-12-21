import { Routes } from '@angular/router';
import { EmployeesComponent } from './employees.component';
import { DepartmentsComponent } from './departments.component';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'employees' },
  { path: 'employees', component: EmployeesComponent, title: 'Employees · Company' },
  { path: 'departments', component: DepartmentsComponent, title: 'Departments · Company' },
  // The report viewer is large: load it only when the Reports page is opened.
  { path: 'reports', loadComponent: () => import('./reports.component').then((m) => m.ReportsComponent), title: 'Reports · Company' },
  { path: '**', redirectTo: 'employees' },
];
