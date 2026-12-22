import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { api, type Department } from '../api';

export function DepartmentsPage() {
  const [departments, setDepartments] = useState<Department[]>([]);
  const [editing, setEditing] = useState<Department | null>(null);
  const [title, setTitle] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(true);

  const run = useCallback(async (work: () => Promise<unknown>) => {
    setBusy(true);
    try {
      await work();
      setError('');
      setDepartments(await api.departments());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }, []);

  useEffect(() => { run(async () => {}); }, [run]);

  const cancel = () => { setEditing(null); setTitle(''); };

  const save = (e: FormEvent) => {
    e.preventDefault();
    const input = { title: title.trim() };
    run(async () => {
      if (editing) await api.updateDepartment(editing.id, input);
      else await api.createDepartment(input);
      cancel();
    });
  };

  const remove = (d: Department) => {
    if (confirm(`Delete the department "${d.title}"?`)) run(() => api.deleteDepartment(d.id));
  };

  return (
    <main>
      <h1>Departments</h1>
      {error && <div className="error">{error}</div>}

      <div className="card">
        <form className="grid" onSubmit={save}>
          <label>{editing ? 'Rename department' : 'New department'}
            <input value={title} onChange={(e) => setTitle(e.target.value)} required maxLength={50} placeholder="Title" />
          </label>
          <div className="toolbar" style={{ margin: 0 }}>
            <button className="primary" type="submit" disabled={!title.trim() || busy}>{editing ? 'Save' : 'Add'}</button>
            {editing && <button type="button" onClick={cancel}>Cancel</button>}
          </div>
        </form>
      </div>

      <div className="card">
        <table>
          <thead><tr><th>ID</th><th>Title</th><th className="num">Employees</th><th /></tr></thead>
          <tbody>
            {departments.map((d) => (
              <tr key={d.id}>
                <td className="muted">{d.id}</td>
                <td>{d.title}</td>
                <td className="num"><span className="badge">{d.employeeCount}</span></td>
                <td className="actions">
                  <button className="link" onClick={() => { setEditing(d); setTitle(d.title ?? ''); setError(''); }}>Edit</button>
                  <button className="link danger" onClick={() => remove(d)}>Delete</button>
                </td>
              </tr>
            ))}
            {departments.length === 0 && (
              <tr><td colSpan={4} className="muted">{busy ? 'Loading…' : 'No departments yet.'}</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </main>
  );
}
