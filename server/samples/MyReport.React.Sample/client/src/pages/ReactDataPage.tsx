import { useEffect, useState } from 'react';
import { MyReportViewer, type MyReportDefinition } from 'react-my-report';
import { api, type Order } from '../api';
import { Filter, type FilterValues } from './Filter';

/**
 * Client mode: React loads the layout and the rows itself (from any API, a store, props…) and hands both to the
 * viewer. Use this when the data is already in your React app.
 */
export function ReactDataPage({ report }: { report: string }) {
  const [filter, setFilter] = useState<FilterValues>({ Country: '', MinAmount: 0 });
  const [layout, setLayout] = useState<MyReportDefinition | null>(null);
  const [rows, setRows] = useState<Order[]>([]);
  const [error, setError] = useState('');

  useEffect(() => { api.report(report).then(setLayout, (e) => setError(String(e))); }, [report]);
  useEffect(() => { api.orders(filter.Country, filter.MinAmount).then(setRows, (e) => setError(String(e))); }, [filter]);

  return (
    <div className="full">
      <Filter value={filter} onApply={setFilter}>
        <span className="muted">{rows.length} rows loaded by React{error && ' · ⚠ ' + error}</span>
      </Filter>
      {layout && (
        <MyReportViewer
          report={layout}
          datasource={rows}
          params={filter}
          allowOpen={false}
          style={{ height: 'calc(100vh - 118px)' }}
        />
      )}
    </div>
  );
}
