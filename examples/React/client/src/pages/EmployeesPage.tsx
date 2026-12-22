import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { api, money, type Department, type Employee, type EmployeeInput } from '../api';

const empty: EmployeeInput = { name: '', salary: null, departmentId: null, managerId: null };
const toId = (value: string) => (value === '' ? null : Number(value));

export function EmployeesPage() {
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [everyone, setEveryone] = useState<Employee[]>([]);
  const [departments, setDepartments] = useState<Department[]>([]);
  const [form, setForm] = useState<EmployeeInput>(empty);
  const [editingId, setEditingId] = useState<number | null>(null);
  const [search, setSearch] = useState('');
  const [filterDepartment, setFilterDepartment] = useState<number | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(true);
  const [version, setVersion] = useState(0); // bump to reload after a change

  useEffect(() => { api.departments().then(setDepartments, (e) => setError(e.message)); }, []);

  // The list, filtered on the server. Ignores answers that arrive after a newer search.
  useEffect(() => {
    let current = true;
    setBusy(true);
    Promise.all([api.employees({ departmentId: filterDepartment, search }), api.employees()])
      .then(([rows, all]) => { if (current) { setEmployees(rows); setEveryone(all); } })
      .catch((e) => current && setError(e.message))
      .finally(() => current && setBusy(false));
    return () => { current = false; };
  }, [search, filterDepartment, version]);

  const run = useCallback(async (work: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await work();
      setError('');
      setVersion((v) => v + 1);
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  }, []);

  const cancel = () => { setEditingId(null); setForm(empty); };

  const save = (e: FormEvent) => {
    e.preventDefault();
    const input = { ...form, name: form.name.trim() };
    run(async () => {
      if (editingId) await api.updateEmployee(editingId, input);
      else await api.createEmployee(input);
      cancel();
    });
  };

  const edit = (e: Employee) => {
    setEditingId(e.id);
    setForm({ name: e.name ?? '', salary: e.salary, departmentId: e.departmentId, managerId: e.managerId });
    setError('');
  };

  const remove = (e: Employee) => {
    if (confirm(`Delete ${e.name}?`)) run(() => api.deleteEmployee(e.id));
  };

  // Anyone but the employee being edited can be picked as manager (the API also refuses cycles).
  const managers = everyone.filter((e) => e.id !== editingId);

  return (
    <main>
      <h1>Employees</h1>
      {error && <div className="error">{error}</div>}

      <div className="card">
        <form className="grid" onSubmit={save}>
          <label>Name
            <input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required maxLength={50} />
          </label>
          <label>Salary
            <input type="number" min={0} max={9999.99999} step="0.01" value={form.salary ?? ''}
                   onChange={(e) => setForm({ ...form, salary: e.target.value === '' ? null : Number(e.target.value) })} />
          </label>
          <label>Department
            <select value={form.departmentId ?? ''} onChange={(e) => setForm({ ...form, departmentId: toId(e.target.value) })}>
              <option value="">— none —</option>
              {departments.map((d) => <option key={d.id} value={d.id}>{d.title}</option>)}
            </select>
          </label>
          <label>Manager
            <select value={form.managerId ?? ''} onChange={(e) => setForm({ ...form, managerId: toId(e.target.value) })}>
              <option value="">— none —</option>
              {managers.map((m) => <option key={m.id} value={m.id}>{m.name}</option>)}
            </select>
          </label>
          <div className="toolbar" style={{ margin: 0 }}>
            <button className="primary" type="submit" disabled={!form.name.trim() || busy}>{editingId ? 'Save' : 'Add employee'}</button>
            {editingId && <button type="button" onClick={cancel}>Cancel</button>}
          </div>
        </form>
      </div>

      <div className="card">
        <div className="toolbar">
          <input placeholder="Search by name" value={search} onChange={(e) => setSearch(e.target.value)} />
          <select value={filterDepartment ?? ''} onChange={(e) => setFilterDepartment(toId(e.target.value))}>
            <option value="">All departments</option>
            {departments.map((d) => <option key={d.id} value={d.id}>{d.title}</option>)}
          </select>
          <span className="grow" />
          <span className="muted">{employees.length} employee(s)</span>
        </div>
        <table>
          <thead><tr><th>ID</th><th>Name</th><th className="num">Salary</th><th>Department</th><th>Manager</th><th /></tr></thead>
          <tbody>
            {employees.map((e) => (
              <tr key={e.id}>
                <td className="muted">{e.id}</td>
                <td>{e.name}</td>
                <td className="num">{e.salary == null ? '' : money.format(e.salary)}</td>
                <td>{e.departmentTitle ?? '—'}</td>
                <td>{e.managerName ?? '—'}</td>
                <td className="actions">
                  <button className="link" onClick={() => edit(e)}>Edit</button>
                  <button className="link danger" onClick={() => remove(e)}>Delete</button>
                </td>
              </tr>
            ))}
            {employees.length === 0 && (
              <tr><td colSpan={6} className="muted">{busy ? 'Loading…' : 'No employees match.'}</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </main>
  );
}
