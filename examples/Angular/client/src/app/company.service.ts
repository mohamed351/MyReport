import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface Department { id: number; title: string | null; employeeCount: number; }
export interface DepartmentInput { title: string; }

export interface Employee {
  id: number;
  name: string | null;
  salary: number | null;
  departmentId: number | null;
  departmentTitle: string | null;
  managerId: number | null;
  managerName: string | null;
}
export interface EmployeeInput { name: string; salary: number | null; departmentId: number | null; managerId: number | null; }

/** Calls the ASP.NET Core API (Api/Controllers). In development, proxy.conf.json sends /api to http://localhost:5290. */
@Injectable({ providedIn: 'root' })
export class CompanyService {
  private readonly http = inject(HttpClient);

  departments(): Observable<Department[]> { return this.http.get<Department[]>('/api/departments'); }
  createDepartment(input: DepartmentInput) { return this.http.post<Department>('/api/departments', input); }
  updateDepartment(id: number, input: DepartmentInput) { return this.http.put<void>(`/api/departments/${id}`, input); }
  deleteDepartment(id: number) { return this.http.delete<void>(`/api/departments/${id}`); }

  employees(filter: { departmentId?: number | null; search?: string } = {}): Observable<Employee[]> {
    let params = new HttpParams();
    if (filter.departmentId != null) params = params.set('departmentId', filter.departmentId);
    if (filter.search?.trim()) params = params.set('search', filter.search.trim());
    return this.http.get<Employee[]>('/api/employees', { params });
  }
  createEmployee(input: EmployeeInput) { return this.http.post<Employee>('/api/employees', input); }
  updateEmployee(id: number, input: EmployeeInput) { return this.http.put<void>(`/api/employees/${id}`, input); }
  deleteEmployee(id: number) { return this.http.delete<void>(`/api/employees/${id}`); }
}

/** Turns an ASP.NET Core problem-details answer (409, 400 validation) into one readable line. */
export function errorText(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    const body = error.error;
    if (body?.errors) return Object.values(body.errors as Record<string, string[]>).flat().join(' ');
    if (body?.detail) return body.detail;
    if (body?.title) return body.title;
    if (error.status === 0 || error.status === 504) return 'The API is not running (dotnet run in examples/Angular/Api).';
    return `${error.status} ${error.statusText}`;
  }
  return String(error);
}
