import { useEffect, useState } from 'react';
import { ReportsPage } from './pages/ReportsPage';
import { ViewerPage } from './pages/ViewerPage';
import { ReactDataPage } from './pages/ReactDataPage';
import { DesignerPage } from './pages/DesignerPage';
import { ErrorBoundary } from './ErrorBoundary';

export type Page = 'reports' | 'viewer' | 'data' | 'designer';

/** The page and report in the URL hash, e.g. #/viewer/SalesByCountry.report.json (no router package needed). */
function readHash(): { page: Page; report: string } {
  const [, page = 'reports', report = 'SalesByCountry.report.json'] = window.location.hash.split('/');
  return { page: (['reports', 'viewer', 'data', 'designer'].includes(page) ? page : 'reports') as Page, report: decodeURIComponent(report) };
}

export function go(page: Page, report?: string) {
  window.location.hash = `/${page}` + (report ? `/${encodeURIComponent(report)}` : '');
}

const tabs: [Page, string][] = [
  ['reports', 'Reports'],
  ['viewer', 'Viewer (server data)'],
  ['data', 'Viewer (data from React)'],
  ['designer', 'Designer'],
];

export function App() {
  const [route, setRoute] = useState(readHash);
  useEffect(() => {
    const onChange = () => setRoute(readHash());
    window.addEventListener('hashchange', onChange);
    return () => window.removeEventListener('hashchange', onChange);
  }, []);

  return (
    <>
      <header className="top">
        <a className="brand" href="#/reports">MyReport <span>React + ASP.NET Core</span></a>
        <nav>
          {tabs.map(([page, label]) => (
            <a key={page} className={route.page === page ? 'active' : ''} onClick={() => go(page, page === 'reports' ? undefined : route.report)}>
              {label}
            </a>
          ))}
        </nav>
      </header>
      <ErrorBoundary key={route.page}>
        {route.page === 'reports' && <ReportsPage />}
        {route.page === 'viewer' && <ViewerPage report={route.report} />}
        {route.page === 'data' && <ReactDataPage report={route.report} />}
        {route.page === 'designer' && <DesignerPage report={route.report} />}
      </ErrorBoundary>
    </>
  );
}
