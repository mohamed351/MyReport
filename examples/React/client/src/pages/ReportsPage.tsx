import { useEffect, useMemo, useState } from 'react';
import { MyReportViewer } from 'react-my-report';
import { api, type Department } from '../api';

/**
 * Reports through ReportsController only (/api/reports). The page never names an engine, a file or a connection:
 *   GET  /api/reports                     which engine runs, which formats it can make, which reports exist
 *   POST /api/reports/data                what <MyReportViewer server="/api/reports"> calls to show a report
 *   GET  /api/reports/{name}/{format}?..  html, print, csv, excel, word (and pdf when the engine is Stimulsoft)
 * The controller hands every call to IReportAdapter, which runs the SQL / stored procedure on the server.
 */
interface ReportInfo { name: string; title: string; parameters: string[]; }
interface ReportsInfo { engine: string; formats: string[]; reports: ReportInfo[]; }

// Button text per format; html and print open in a new tab, the others download a file.
const LABELS: Record<string, string> = { html: 'HTML', print: 'Print', csv: 'CSV', excel: 'Excel', word: 'Word', pdf: 'PDF' };

export function ReportsPage() {
  const [info, setInfo] = useState<ReportsInfo | null>(null);
  const [error, setError] = useState('');
  const [report, setReport] = useState('');
  const [departmentId, setDepartmentId] = useState<number | null>(null);
  const [departments, setDepartments] = useState<Department[]>([]);
  const [status, setStatus] = useState('');

  useEffect(() => {
    fetch('/api/reports')
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(`GET /api/reports: ${r.status}`))))
      .then((data: ReportsInfo) => { setInfo(data); setReport(data.reports[0]?.name ?? ''); })
      .catch((e: Error) => setError(e.message));
    api.departments().then(setDepartments, () => {});
  }, []);

  const current = info?.reports.find((r) => r.name === report);
  const byDepartment = current?.parameters.some((p) => p.toLowerCase() === 'departmentid') ?? false;

  // A new object only when a value changes, so the viewer reloads only then. Empty = NULL = every department.
  const params = useMemo(
    () => (byDepartment ? { DepartmentID: departmentId ?? '' } : {}),
    [byDepartment, departmentId],
  );
  const query = byDepartment && departmentId != null ? `?DepartmentID=${departmentId}` : '';

  if (error) return <main><div className="card error">{error}</div></main>;
  if (!info) return <main><p className="muted">Loading reports…</p></main>;

  return (
    <main className="wide">
      <div className="toolbar">
        <select value={report} onChange={(e) => { setReport(e.target.value); setStatus(''); }}>
          {info.reports.map((r) => <option key={r.name} value={r.name}>{r.title || r.name}</option>)}
        </select>
        {byDepartment && (
          <select value={departmentId ?? ''} onChange={(e) => setDepartmentId(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">All departments</option>
            {departments.map((d) => <option key={d.id} value={d.id}>{d.title}</option>)}
          </select>
        )}
        <span className="grow" />
        <span className="badge">engine: {info.engine}</span>
        <span className="muted">{status}</span>
        {info.formats.map((f) => (
          <a key={f} className="button" href={`/api/reports/${report}/${f}${query}`} target="_blank" rel="noreferrer">
            {LABELS[f] ?? f.toUpperCase()}
          </a>
        ))}
      </div>
      {info.engine === 'MyReport' ? (
        <MyReportViewer
          server="/api/reports" // the viewer POSTs to /api/reports/data → ReportsController.ViewerData
          path={report}         // the neutral name; the adapter adds .report.json
          params={params}
          allowOpen={false}
          onDataLoaded={(rows) => setStatus(`${rows.length} rows`)}
          onLoadError={(message) => setStatus('⚠ ' + message)}
          style={{ display: 'block', height: 'calc(100vh - 130px)' }}
        />
      ) : (
        <div className="card muted">
          The API runs the {info.engine} engine. Its reports use {info.engine}'s own viewer
          (POST /api/reports/viewer/InitViewer, GetReport, ViewerEvent); the download buttons above work as they are.
        </div>
      )}
    </main>
  );
}
