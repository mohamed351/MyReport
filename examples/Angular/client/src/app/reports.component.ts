import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MyReportViewerComponent } from 'angular-my-report';
import { CompanyService, Department } from './company.service';

const BY_DEPARTMENT = 'EmployeesByDepartment.report.json';

/**
 * Server mode: the viewer asks the report server (/myreport, MapMyReport in Program.cs) for the report and its rows.
 * The server runs the report's SQL / stored procedure on the "Company" connection, so the browser never sees SQL
 * or connection strings.
 */
@Component({
  selector: 'app-reports',
  imports: [FormsModule, MyReportViewerComponent],
  template: `
    <main class="wide">
      <div class="toolbar">
        <select [ngModel]="report()" (ngModelChange)="report.set($event)">
          <option value="EmployeesByDepartment.report.json">Employees by department (stored procedure)</option>
          <option value="Employees.report.json">Employees (SQL)</option>
        </select>
        @if (report() === byDepartment) {
          <select [ngModel]="departmentId()" (ngModelChange)="departmentId.set($event)">
            <option [ngValue]="null">All departments</option>
            @for (d of departments(); track d.id) { <option [ngValue]="d.id">{{ d.title }}</option> }
          </select>
        }
        <span class="grow"></span>
        <span class="muted">{{ status() }}</span>
        <a class="button" [href]="csvUrl()">CSV</a>
      </div>
      <myreport-viewer
        server="/myreport"
        [path]="report()"
        [params]="params()"
        [allowOpen]="false"
        (dataLoaded)="status.set($event.length + ' rows')"
        (loadError)="status.set('⚠ ' + $event)"
        style="display: block; height: calc(100vh - 130px)" />
    </main>
  `,
})
export class ReportsComponent {
  readonly byDepartment = BY_DEPARTMENT;
  readonly departments = signal<Department[]>([]);
  readonly status = signal('');
  readonly report = signal(BY_DEPARTMENT);
  readonly departmentId = signal<number | null>(null);

  /** A new object only when a value changes, so the viewer reloads only then. Empty = NULL = every department. */
  readonly params = computed<Record<string, unknown>>(() =>
    this.report() === BY_DEPARTMENT ? { DepartmentID: this.departmentId() ?? '' } : {});

  readonly csvUrl = computed(() => {
    const id = this.report() === BY_DEPARTMENT ? this.departmentId() : null;
    return `/myreport/export/csv?report=${encodeURIComponent(this.report())}` + (id != null ? `&DepartmentID=${id}` : '');
  });

  constructor() {
    inject(CompanyService).departments().subscribe((d) => this.departments.set(d));
  }
}
