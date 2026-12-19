import { useState } from 'react';
import { MyReportDesigner } from 'react-my-report';
import { api } from '../api';
import { go } from '../App';

/** The web designer: opens a report from the API, designs against /api/orders, and Save writes it back. */
export function DesignerPage({ report }: { report: string }) {
  const [status, setStatus] = useState('Press Save in the designer to write the report back to the server.');

  async function save(definition: unknown) {
    setStatus('Saving…');
    try {
      await api.saveReport(report, definition);
      setStatus('Saved ' + new Date().toLocaleTimeString());
    } catch (e) {
      setStatus('Not saved: ' + String(e));
    }
  }

  return (
    <div className="full">
      <div className="filter">
        <strong>Designing <code>{report}</code></strong>
        <span className="muted">{status}</span>
        <span className="spacer" />
        <button onClick={() => go('viewer', report)}>Open in viewer</button>
      </div>
      <MyReportDesigner
        key={report}
        path={`/api/designer/report/${encodeURIComponent(report)}`}
        datasource="/api/orders"
        type="json"
        download={false}
        brand="MyReport"
        onSave={save}
        style={{ height: 'calc(100vh - 118px)' }}
      />
    </div>
  );
}
