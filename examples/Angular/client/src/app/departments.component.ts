import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { CompanyService, Department, errorText } from './company.service';

@Component({
  selector: 'app-departments',
  imports: [FormsModule],
  template: `
    <main>
      <h1>Departments</h1>
      @if (error()) { <div class="error">{{ error() }}</div> }

      <div class="card">
        <form class="grid" (ngSubmit)="save()">
          <label>{{ editing() ? 'Rename department' : 'New department' }}
            <input name="title" [(ngModel)]="title" required maxlength="50" placeholder="Title" />
          </label>
          <div class="toolbar" style="margin: 0">
            <button class="primary" type="submit" [disabled]="!title.trim() || busy()">{{ editing() ? 'Save' : 'Add' }}</button>
            @if (editing()) { <button type="button" (click)="cancel()">Cancel</button> }
          </div>
        </form>
      </div>

      <div class="card">
        <table>
          <thead><tr><th>ID</th><th>Title</th><th class="num">Employees</th><th></th></tr></thead>
          <tbody>
            @for (d of departments(); track d.id) {
              <tr>
                <td class="muted">{{ d.id }}</td>
                <td>{{ d.title }}</td>
                <td class="num"><span class="badge">{{ d.employeeCount }}</span></td>
                <td class="actions">
                  <button class="link" (click)="edit(d)">Edit</button>
                  <button class="link danger" (click)="remove(d)">Delete</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="4" class="muted">{{ busy() ? 'Loading…' : 'No departments yet.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    </main>
  `,
})
export class DepartmentsComponent {
  private readonly api = inject(CompanyService);
  readonly departments = signal<Department[]>([]);
  readonly editing = signal<Department | null>(null);
  readonly error = signal('');
  readonly busy = signal(false);
  title = '';

  constructor() { this.load(); }

  load() {
    this.busy.set(true);
    this.api.departments().subscribe({
      next: (rows) => { this.departments.set(rows); this.busy.set(false); },
      error: (e) => this.fail(e),
    });
  }

  edit(d: Department) { this.editing.set(d); this.title = d.title ?? ''; this.error.set(''); }
  cancel() { this.editing.set(null); this.title = ''; }

  save() {
    const input = { title: this.title.trim() };
    const current = this.editing();
    this.busy.set(true);
    const call: Observable<unknown> = current ? this.api.updateDepartment(current.id, input) : this.api.createDepartment(input);
    call.subscribe({ next: () => { this.cancel(); this.error.set(''); this.load(); }, error: (e) => this.fail(e) });
  }

  remove(d: Department) {
    if (!confirm(`Delete the department "${d.title}"?`)) return;
    this.api.deleteDepartment(d.id).subscribe({ next: () => { this.error.set(''); this.load(); }, error: (e) => this.fail(e) });
  }

  private fail(e: unknown) { this.error.set(errorText(e)); this.busy.set(false); }
}
