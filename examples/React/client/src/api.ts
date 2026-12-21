// Calls the ASP.NET Core API (Api/Controllers). In development, vite.config.ts sends /api to http://localhost:5291.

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

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  let response: Response;
  try {
    response = await fetch(url, {
      ...init,
      headers: init?.body ? { 'Content-Type': 'application/json' } : undefined,
    });
  } catch {
    throw new Error('The API is not running (dotnet run in examples/React/Api).');
  }
  if (!response.ok) throw new Error(await problemText(response));
  return response.status === 204 ? (undefined as T) : ((await response.json()) as T);
}

/** Turns an ASP.NET Core problem-details answer (409, 400 validation) into one readable line. */
async function problemText(response: Response): Promise<string> {
  if (response.status === 502 || response.status === 504) return 'The API is not running (dotnet run in examples/React/Api).';
  try {
    const body = await response.json();
    if (body.errors) return Object.values(body.errors as Record<string, string[]>).flat().join(' ');
    return body.detail ?? body.title ?? `${response.status} ${response.statusText}`;
  } catch {
    return `${response.status} ${response.statusText}`;
  }
}

const json = (method: string, body: unknown): RequestInit => ({ method, body: JSON.stringify(body) });

export const api = {
  departments: () => request<Department[]>('/api/departments'),
  createDepartment: (input: DepartmentInput) => request<Department>('/api/departments', json('POST', input)),
  updateDepartment: (id: number, input: DepartmentInput) => request<void>(`/api/departments/${id}`, json('PUT', input)),
  deleteDepartment: (id: number) => request<void>(`/api/departments/${id}`, { method: 'DELETE' }),

  employees: (filter: { departmentId?: number | null; search?: string } = {}) => {
    const q = new URLSearchParams();
    if (filter.departmentId != null) q.set('departmentId', String(filter.departmentId));
    if (filter.search?.trim()) q.set('search', filter.search.trim());
    const query = q.toString();
    return request<Employee[]>(`/api/employees${query ? '?' + query : ''}`);
  },
  createEmployee: (input: EmployeeInput) => request<Employee>('/api/employees', json('POST', input)),
  updateEmployee: (id: number, input: EmployeeInput) => request<void>(`/api/employees/${id}`, json('PUT', input)),
  deleteEmployee: (id: number) => request<void>(`/api/employees/${id}`, { method: 'DELETE' }),
};

export const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
