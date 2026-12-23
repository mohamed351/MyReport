// Cached Intl objects. `n.toLocaleString(undefined, opts)` and `a.localeCompare(b, undefined, opts)` build a new
// formatter / collator on every call, which dominates the time of a 20,000-row report. These give the same results.

const numberFormats = new Map<string, Intl.NumberFormat>();

/** Same as `n.toLocaleString(undefined, opts)`, with the formatter cached per option set. */
export function formatNumber(n: number, opts: Intl.NumberFormatOptions): string {
  const key = `${opts.style}|${opts.currency ?? ''}|${opts.minimumFractionDigits ?? ''}|${opts.maximumFractionDigits ?? ''}`;
  let f = numberFormats.get(key);
  if (!f) {
    f = new Intl.NumberFormat(undefined, opts);
    numberFormats.set(key, f);
  }
  return f.format(n);
}

let dateFmt: Intl.DateTimeFormat | undefined;
let timeFmt: Intl.DateTimeFormat | undefined;
let dateTimeFmt: Intl.DateTimeFormat | undefined;

/** Same as `d.toLocaleDateString()`. */
export const formatDate = (d: Date) => (dateFmt ??= new Intl.DateTimeFormat(undefined, { year: 'numeric', month: 'numeric', day: 'numeric' })).format(d);
/** Same as `d.toLocaleTimeString()`. */
export const formatTime = (d: Date) => (timeFmt ??= new Intl.DateTimeFormat(undefined, { hour: 'numeric', minute: 'numeric', second: 'numeric' })).format(d);
/** Same as `d.toLocaleString()`. */
export const formatDateTime = (d: Date) =>
  (dateTimeFmt ??= new Intl.DateTimeFormat(undefined, { year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric', second: 'numeric' })).format(d);

let natural: Intl.Collator | undefined;
let naturalBase: Intl.Collator | undefined;

/** Same as `a.localeCompare(b, undefined, { numeric: true })`. */
export const compareNatural = (a: string, b: string) => (natural ??= new Intl.Collator(undefined, { numeric: true })).compare(a, b);
/** Same as `a.localeCompare(b, undefined, { numeric: true, sensitivity: 'base' })`. */
export const compareNaturalBase = (a: string, b: string) => (naturalBase ??= new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' })).compare(a, b);
