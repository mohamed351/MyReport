import { useEffect, useState } from 'react';
import { api } from '../api';

export type FilterValues = {
  Country: string;
  MinAmount: number;
  [name: string]: unknown; // report parameters by name
};

/** A plain React form; its values become the report's parameters when Show is pressed. */
export function Filter({ value, onApply, children }: { value: FilterValues; onApply: (v: FilterValues) => void; children?: React.ReactNode }) {
  const [countries, setCountries] = useState<string[]>([]);
  const [draft, setDraft] = useState(value);
  useEffect(() => { api.countries().then(setCountries, () => setCountries([])); }, []);

  return (
    <form className="filter" onSubmit={(e) => { e.preventDefault(); onApply(draft); }}>
      <label>Country
        <select value={draft.Country} onChange={(e) => setDraft({ ...draft, Country: e.target.value })}>
          <option value="">All countries</option>
          {countries.map((c) => <option key={c}>{c}</option>)}
        </select>
      </label>
      <label>Minimum amount
        <input type="number" min={0} step={50} value={draft.MinAmount}
               onChange={(e) => setDraft({ ...draft, MinAmount: Number(e.target.value) || 0 })} />
      </label>
      <button type="submit" className="primary">Show</button>
      <span className="spacer" />
      {children}
    </form>
  );
}
