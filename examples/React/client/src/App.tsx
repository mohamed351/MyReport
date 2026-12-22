import { Suspense, lazy, useEffect, useState } from 'react';
import { EmployeesPage } from './pages/EmployeesPage';
import { DepartmentsPage } from './pages/DepartmentsPage';

// The report viewer is large: load it only when the Reports page is opened.
const ReportsPage = lazy(() => import('./pages/ReportsPage').then((m) => ({ default: m.ReportsPage })));

const pages = { employees: 'Employees', departments: 'Departments', reports: 'Reports' } as const;
type Page = keyof typeof pages;

/** The current page, from the URL path (/employees, /departments, /reports). The API serves index.html for all of them. */
function usePage(): [Page, (page: Page) => void] {
  const read = (): Page => {
    const name = location.pathname.replace(/^\/+/, '').split('/')[0];
    return name in pages ? (name as Page) : 'employees';
  };
  const [page, setPage] = useState<Page>(read);
  useEffect(() => {
    const onPop = () => setPage(read());
    addEventListener('popstate', onPop);
    return () => removeEventListener('popstate', onPop);
  }, []);
  const go = (next: Page) => {
    history.pushState(null, '', '/' + next);
    setPage(next);
  };
  return [page, go];
}

export function App() {
  const [page, go] = usePage();
  useEffect(() => { document.title = `${pages[page]} · Company`; }, [page]);

  return (
    <>
      <header className="top">
        <div className="brand">Company <span>React</span></div>
        <nav>
          {(Object.keys(pages) as Page[]).map((p) => (
            <a key={p} href={'/' + p} className={p === page ? 'active' : ''}
               onClick={(e) => { e.preventDefault(); go(p); }}>
              {pages[p]}
            </a>
          ))}
        </nav>
      </header>
      {page === 'employees' && <EmployeesPage />}
      {page === 'departments' && <DepartmentsPage />}
      {page === 'reports' && (
        <Suspense fallback={<main className="muted">Loading the report viewer…</main>}>
          <ReportsPage />
        </Suspense>
      )}
    </>
  );
}
