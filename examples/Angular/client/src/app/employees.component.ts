import { Component, computed, inject, signal } from '@angular/core';
import { CurrencyPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { CompanyService, Department, Employee, EmployeeInput, errorText } from './company.service';

const empty = (): EmployeeInput => ({ name: '', salary: null, departmentId: null, managerId: null });

@Component({
  selector: 'app-employees',
  imports: [FormsModule, CurrencyPipe],
  template: `
    <main>
      <h1>Employees</h1>
      @if (error()) { <div class="error">{{ error() }}</div> }

      <div class="card">
        <form class="grid" (ngSubmit)="save()">
          <label>Name
            <input name="name" [(ngModel)]="form.name" required maxlength="50" />
          </label>
          <label>Salary
            <input name="salary" type="number" min="0" max="9999.99999" step="0.01" [(ngModel)]="form.salary" />
          </label>
          <label>Department
            <select name="departmentId" [(ngModel)]="form.departmentId">
              <option [ngValue]="null">— none —</option>
              @for (d of departments(); track d.id) { <option [ngValue]="d.id">{{ d.title }}</option> }
            </select>
          </label>
          <label>Manager
            <select name="managerId" [(ngModel)]="form.managerId">
              <option [ngValue]="null">— none —</option>
              @for (m of managers(); track m.id) { <option [ngValue]="m.id">{{ m.name }}</option> }
            </select>
          </label>
          <div class="toolbar" style="margin: 0">
            <button class="primary" type="submit" [disabled]="!form.name.trim() || busy()">{{ editingId() ? 'Save' : 'Add employee' }}</button>
            @if (editingId()) { <button type="button" (click)="cancel()">Cancel</button> }
          </div>
        </form>
      </div>

      <div class="card">
        <div class="toolbar">
          <input placeholder="Search by name" [(ngModel)]="search" (ngModelChange)="load()" />
          <select [(ngModel)]="filterDepartment" (ngModelChange)="load()">
            <option [ngValue]="null">All departments</option>
            @for (d of departments(); track d.id) { <option [ngValue]="d.id">{{ d.title }}</option> }
          </select>
          <span class="grow"></span>
          <span class="muted">{{ employees().length }} employee(s)</span>
        </div>
        <table>
          <thead><tr><th>ID</th><th>Name</th><th class="num">Salary</th><th>Department</th><th>Manager</th><th></th></tr></thead>
          <tbody>
            @for (e of employees(); track e.id) {
              <tr>
                <td class="muted">{{ e.id }}</td>
                <td>{{ e.name }}</td>
                <td class="num">{{ e.salary | currency: 'USD' : 'symbol' : '1.2-2' }}</td>
                <td>{{ e.departmentTitle ?? '—' }}</td>
                <td>{{ e.managerName ?? '—' }}</td>
                <td class="actions">
                  <button class="link" (click)="edit(e)">Edit</button>
                  <button class="link danger" (click)="remove(e)">Delete</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ busy() ? 'Loading…' : 'No employees match.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </main>
  `,
})
export class EmployeesComponent {
  private readonly api = inject(CompanyService);
  readonly employees = signal<Employee[]>([]);
  readonly everyone = signal<Employee[]>([]);
  readonly departments = signal<Department[]>([]);
  readonly editingId = signal<number | null>(null);
  readonly error = signal('');
  readonly busy = signal(false);
  /** Anyone but the employee being edited can be picked as manager (the API also refuses cycles). */
  readonly managers = computed(() => this.everyone().filter((e) => e.id !== this.editingId()));

  form: EmployeeInput = empty();
  search = '';
  filterDepartment: number | null = null;

  constructor() {
    this.api.departments().subscribe({ next: (d) => this.departments.set(d), error: (e) => this.fail(e) });
    this.load();
  }

  load() {
    this.busy.set(true);
    this.api.employees({ departmentId: this.filterDepartment, search: this.search }).subscribe({
      next: (rows) => { this.employees.set(rows); this.busy.set(false); },
      error: (e) => this.fail(e),
    });
    this.api.employees().subscribe({ next: (rows) => this.everyone.set(rows) });
  }

  edit(e: Employee) {
    this.editingId.set(e.id);
    this.form = { name: e.name ?? '', salary: e.salary, departmentId: e.departmentId, managerId: e.managerId };
    this.error.set('');
  }

  cancel() { this.editingId.set(null); this.form = empty(); }

  save() {
    const id = this.editingId();
    const input: EmployeeInput = { ...this.form, name: this.form.name.trim() };
    this.busy.set(true);
    const call: Observable<unknown> = id ? this.api.updateEmployee(id, input) : this.api.createEmployee(input);
    call.subscribe({ next: () => { this.cancel(); this.error.set(''); this.load(); }, error: (e) => this.fail(e) });
  }

  remove(e: Employee) {
    if (!confirm(`Delete ${e.name}?`)) return;
    this.api.deleteEmployee(e.id).subscribe({ next: () => { this.error.set(''); this.load(); }, error: (err) => this.fail(err) });
  }

  private fail(e: unknown) { this.error.set(errorText(e)); this.busy.set(false); }
}
