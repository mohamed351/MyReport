// Calls to the ASP.NET Core API (Api/Program.cs).

// ASP.NET Core sends camelCase JSON by default; the order rows keep their field names (Api/Program.cs).
export interface ReportInfo {
  path: string;
  name: string;
  parameters: string[];
}

export interface Order {
  OrderID: number;
  OrderDate: string;
  Customer: string;
  Country: string;
  Product: string;
  Quantity: number;
  UnitPrice: number;
  Amount: number;
}

async function get<T>(url: string): Promise<T> {
  const res = await fetch(url);
  if (!res.ok) throw new Error(`${url}: ${res.status} ${await res.text()}`);
  return res.json() as Promise<T>;
}

export const api = {
  reports: () => get<ReportInfo[]>('/api/reports'),
  countries: () => get<string[]>('/api/countries'),
  orders: (country: string, minAmount: number) =>
    get<Order[]>(`/api/orders?country=${encodeURIComponent(country)}&minAmount=${minAmount}`),
  report: (name: string) => get<import('react-my-report').MyReportDefinition>(`/api/designer/report/${encodeURIComponent(name)}`),
  async saveReport(name: string, report: unknown): Promise<void> {
    const res = await fetch(`/api/designer/report/${encodeURIComponent(name)}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(report),
    });
    if (!res.ok) throw new Error(await res.text());
  },
};
