import { useEffect, useState } from 'react';
import { api, type ReportInfo } from '../api';
import { go } from '../App';

/** The reports on the server (GET /api/reports). */
export function ReportsPage() {
  const [reports, setReports] = useState<ReportInfo[]>([]);
  const [error, setError] = useState('');
  useEffect(() => { api.reports().then(setReports, (e) => setError(String(e))); }, []);

  return (
    <main className="page">
      <h1>Reports</h1>
      <p className="lead">
        The <code>.report.json</code> files in <code>Api/Reports</code>. Their rows come from <code>OrderRepository</code> on
        the server (your C# code or EF Core), filtered by the report's parameters.
      </p>
      {error && <p className="error">{error}</p>}
      <div className="cards">
        {reports.map((r) => (
          <section className="card" key={r.path}>
            <h2>{r.name}</h2>
            <p className="muted"><code>{r.path}</code></p>
            <p>Parameters: {r.parameters.map((p) => '@' + p).join(', ') || 'none'}</p>
            <div className="actions">
              <button className="primary" onClick={() => go('viewer', r.path)}>View</button>
              <button onClick={() => go('data', r.path)}>View with data from React</button>
              <button onClick={() => go('designer', r.path)}>Design</button>
            </div>
          </section>
        ))}
      </div>
    </main>
  );
}
