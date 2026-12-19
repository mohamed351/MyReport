import { useState } from 'react';
import { MyReportViewer } from 'react-my-report';
import { Filter, type FilterValues } from './Filter';
import { go } from '../App';

/**
 * Server mode: the viewer asks the report server (/myreport, MapMyReport in Program.cs) for the report and its rows.
 * The server runs the report (OnRunning fills in the data from OrderRepository), so the browser never sees SQL,
 * connection strings or rows it isn't allowed to see.
 */
export function ViewerPage({ report }: { report: string }) {
  const [params, setParams] = useState<FilterValues>({ Country: '', MinAmount: 0 });
  const [status, setStatus] = useState('');

  return (
    <div className="full">
      <Filter value={params} onApply={setParams}>
        <span className="muted">{status}</span>
        <a className="button" href={`/myreport/export/csv?report=${encodeURIComponent(report)}&Country=${encodeURIComponent(params.Country)}&MinAmount=${params.MinAmount}`}>CSV</a>
        <a className="button" href={`/myreport/render/${encodeURIComponent(report)}?Country=${encodeURIComponent(params.Country)}&MinAmount=${params.MinAmount}`} target="_blank" rel="noreferrer">Server HTML</a>
        <button type="button" onClick={() => go('designer', report)}>Design</button>
      </Filter>
      <MyReportViewer
        server="/myreport"
        path={report}
        params={params}
        allowOpen={false}
        onDataLoaded={(rows) => setStatus(`${(rows as unknown[]).length} rows`)}
        onLoadError={(message) => setStatus('⚠ ' + message)}
        style={{ height: 'calc(100vh - 118px)' }}
      />
    </div>
  );
}
