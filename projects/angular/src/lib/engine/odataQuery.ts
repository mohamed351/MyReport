import { resolvePath, type EdmEntityType, type EdmProperty, type ODataMetadata } from './odataMetadata';

/**
 * The OData query builder's model, and its conversion to and from the $select / $expand / $filter /
 * $orderby text stored in the report. The text stays the source of truth, so reports built with the
 * GUI work everywhere a hand-written query does, and a report reopens in the GUI by parsing it back.
 *
 * Paths use "/" to follow navigation properties: "name", "department/name".
 */

export type FilterOp = 'eq' | 'ne' | 'gt' | 'ge' | 'lt' | 'le' | 'contains' | 'startswith' | 'endswith' | 'null' | 'notnull';

export interface ODataFilter {
  field: string;
  op: FilterOp;
  /** The value as typed. "@Name" means the report parameter Name. */
  value: string;
}

export interface ODataSort {
  field: string;
  desc: boolean;
}

export interface ODataQuerySpec {
  /** Selected field paths. Empty = all fields of the entity set. */
  select: string[];
  filters: ODataFilter[];
  /** How filters combine. */
  match: 'all' | 'any';
  orderby: ODataSort[];
}

export interface ODataQueryText {
  select: string;
  expand: string;
  filter: string;
  orderby: string;
}

export const OPERATORS: { op: FilterOp; label: string; kinds: string[] }[] = [
  { op: 'eq', label: '=', kinds: ['string', 'number', 'date', 'boolean'] },
  { op: 'ne', label: '≠', kinds: ['string', 'number', 'date', 'boolean'] },
  { op: 'gt', label: '>', kinds: ['number', 'date'] },
  { op: 'ge', label: '≥', kinds: ['number', 'date'] },
  { op: 'lt', label: '<', kinds: ['number', 'date'] },
  { op: 'le', label: '≤', kinds: ['number', 'date'] },
  { op: 'contains', label: 'contains', kinds: ['string'] },
  { op: 'startswith', label: 'starts with', kinds: ['string'] },
  { op: 'endswith', label: 'ends with', kinds: ['string'] },
  { op: 'null', label: 'is empty', kinds: ['string', 'number', 'date', 'boolean'] },
  { op: 'notnull', label: 'is not empty', kinds: ['string', 'number', 'date', 'boolean'] },
];

const COMPARE = new Set(['eq', 'ne', 'gt', 'ge', 'lt', 'le']);

// ---------------------------------------------------------------- generate

interface PathTree {
  props: string[];
  navs: Map<string, PathTree>;
}

function tree(paths: string[]): PathTree {
  const root: PathTree = { props: [], navs: new Map() };
  for (const path of paths) {
    const parts = path.split('/');
    let node = root;
    for (const nav of parts.slice(0, -1)) {
      if (!node.navs.has(nav)) node.navs.set(nav, { props: [], navs: new Map() });
      node = node.navs.get(nav)!;
    }
    const leaf = parts[parts.length - 1];
    if (!node.props.includes(leaf)) node.props.push(leaf);
  }
  return root;
}

/** v4: department($select=name;$expand=manager($select=name)) */
function expandV4(node: PathTree): string {
  return [...node.navs]
    .map(([nav, child]) => {
      const inner: string[] = [];
      if (child.props.length) inner.push(`$select=${child.props.join(',')}`);
      if (child.navs.size) inner.push(`$expand=${expandV4(child)}`);
      return inner.length ? `${nav}(${inner.join(';')})` : nav;
    })
    .join(',');
}

/** Builds $select and $expand from the selected paths. */
export function buildSelectExpand(paths: string[], version: 2 | 4): { select: string; expand: string } {
  if (!paths.length) return { select: '', expand: '' };
  const root = tree(paths);
  if (version === 4) return { select: root.props.join(','), expand: expandV4(root) };
  // v2: $select=name,department/name&$expand=department
  const navPaths = new Set<string>();
  for (const p of paths) {
    const parts = p.split('/');
    if (parts.length > 1) navPaths.add(parts.slice(0, -1).join('/'));
  }
  const deepest = [...navPaths].filter((n) => ![...navPaths].some((o) => o !== n && o.startsWith(n + '/')));
  return { select: paths.join(','), expand: deepest.join(',') };
}

/** Formats a filter value as an OData literal for the property's type. */
export function literal(prop: EdmProperty | undefined, raw: string, version: 2 | 4): string {
  const value = raw.trim();
  const type = (prop?.type ?? 'Edm.String').replace(/^Edm\./, '');
  const param = /^@\w+$/.test(value) ? `{${value}}` : null;

  switch (prop?.kind ?? 'string') {
    case 'number': {
      const v = param ?? value;
      if (version === 2 && type === 'Decimal') return `${v}m`;
      if (version === 2 && type === 'Int64') return `${v}L`;
      return v;
    }
    case 'boolean':
      return param ?? (/^(true|1|yes)$/i.test(value) ? 'true' : 'false');
    case 'date': {
      const v = param ?? value;
      const dateOnly = /^\d{4}-\d{2}-\d{2}$/.test(v) || (param !== null && type !== 'Date');
      if (version === 2) return `datetime'${dateOnly && !param ? `${v}T00:00:00` : v}'`;
      if (type === 'Date') return v;
      return dateOnly && !param ? `${v}T00:00:00Z` : v;
    }
    default:
      if (version === 2 && type === 'Guid') return `guid'${param ?? value}'`;
      if (type === 'Guid') return param ?? value;
      return `'${(param ?? value).replace(/'/g, "''")}'`;
  }
}

function clause(f: ODataFilter, prop: EdmProperty | undefined, version: 2 | 4): string | null {
  if (f.op === 'null') return `${f.field} eq null`;
  if (f.op === 'notnull') return `${f.field} ne null`;
  if (!f.value.trim()) return null; // incomplete row
  const lit = literal(prop, f.value, version);
  if (f.op === 'contains') return version === 4 ? `contains(${f.field},${lit})` : `substringof(${lit},${f.field})`;
  if (f.op === 'startswith' || f.op === 'endswith') return `${f.op}(${f.field},${lit})`;
  return `${f.field} ${f.op} ${lit}`;
}

/** Converts the builder model to the query text stored in the report. */
export function buildQuery(spec: ODataQuerySpec, md: ODataMetadata, type: EdmEntityType | undefined): ODataQueryText {
  const { select, expand } = buildSelectExpand(spec.select, md.version);
  const clauses = spec.filters
    .map((f) => clause(f, resolvePath(md, type, f.field), md.version))
    .filter((c): c is string => !!c);
  return {
    select,
    expand,
    filter: clauses.join(spec.match === 'any' ? ' or ' : ' and '),
    orderby: spec.orderby.filter((o) => o.field).map((o) => (o.desc ? `${o.field} desc` : o.field)).join(','),
  };
}

// ---------------------------------------------------------------- parse

/** Splits on a separator outside quotes and parentheses. */
function splitTop(text: string, sep: string | RegExp): string[] {
  const out: string[] = [];
  let depth = 0;
  let quote = false;
  let start = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === "'") quote = !quote;
    if (quote) continue;
    if (c === '(') depth++;
    else if (c === ')') depth--;
    else if (depth === 0) {
      const rest = text.slice(i);
      const hit = typeof sep === 'string' ? null : rest.match(sep);
      const m = typeof sep === 'string' ? (rest.startsWith(sep) ? sep : null) : hit?.index === 0 ? hit[0] : null;
      if (m) {
        out.push(text.slice(start, i));
        i += m.length - 1;
        start = i + 1;
      }
    }
  }
  out.push(text.slice(start));
  return out.map((s) => s.trim()).filter(Boolean);
}

/** Parses $select/$expand back into paths. Returns null when the text uses things the builder can't show. */
export function parseSelectExpand(select: string, expand: string, version: 2 | 4): string[] | null {
  const paths: string[] = [];
  const name = /^[\w.]+$/;

  if (version === 2) {
    for (const s of splitTop(select, ',')) {
      if (!/^[\w./]+$/.test(s) || s === '*') return null;
      paths.push(s);
    }
    // A bare $expand with no matching select means "all fields of that entity": not representable.
    for (const e of splitTop(expand, ',')) if (!paths.some((p) => p.startsWith(e + '/'))) return null;
    return paths;
  }

  const walk = (prefix: string, sel: string, exp: string): boolean => {
    for (const s of splitTop(sel, ',')) {
      if (!name.test(s)) return false;
      paths.push(prefix + s);
    }
    for (const item of splitTop(exp, ',')) {
      const m = /^(\w+)(?:\((.*)\))?$/.exec(item);
      if (!m) return false;
      let innerSel = '';
      let innerExp = '';
      for (const opt of splitTop(m[2] ?? '', ';')) {
        const o = /^\$(select|expand)=(.*)$/.exec(opt);
        if (!o) return false; // $filter/$top/… inside $expand
        if (o[1] === 'select') innerSel = o[2];
        else innerExp = o[2];
      }
      if (!innerSel && !innerExp) return false; // all fields of the related entity
      if (!walk(`${prefix}${m[1]}/`, innerSel, innerExp)) return false;
    }
    return true;
  };
  return walk('', select, expand) ? paths : null;
}

const LIT =
  String.raw`'(?:[^']|'')*'|datetime'[^']*'|guid'[^']*'|\{@\w+\}|null|true|false|-?\d+(?:\.\d+)?[mMdDfFlL]?|\d{4}-\d{2}-\d{2}(?:T[\d:.]+(?:Z|[+-]\d{2}:\d{2})?)?|[0-9a-fA-F-]{36}`;
const PATH = String.raw`[\w/]+`;

function unliteral(lit: string): string {
  let m: RegExpExecArray | null;
  if ((m = /^'((?:[^']|'')*)'$/.exec(lit))) lit = m[1].replace(/''/g, "'");
  else if ((m = /^(?:datetime|guid)'([^']*)'$/.exec(lit))) lit = m[1];
  else lit = lit.replace(/^(-?\d+(?:\.\d+)?)[mMdDfFlL]$/, '$1');
  if ((m = /^\{(@\w+)\}$/.exec(lit))) return m[1];
  return lit.replace(/^(\d{4}-\d{2}-\d{2})T00:00:00(?:\.0+)?(?:Z)?$/, '$1');
}

/** Parses $filter back into rows. Returns null for anything the builder didn't write (functions, groups, mixed and/or). */
export function parseFilter(filter: string): { filters: ODataFilter[]; match: 'all' | 'any' } | null {
  const text = filter.trim();
  if (!text) return { filters: [], match: 'all' };
  const ands = splitTop(text, / and /i);
  const ors = splitTop(text, / or /i);
  if (ands.length > 1 && ors.length > 1) return null;
  const match = ors.length > 1 ? 'any' : 'all';
  const parts = match === 'any' ? ors : ands;

  const filters: ODataFilter[] = [];
  for (const p of parts) {
    let m: RegExpExecArray | null;
    if ((m = new RegExp(`^(${PATH}) (eq|ne) null$`, 'i').exec(p))) {
      filters.push({ field: m[1], op: m[2].toLowerCase() === 'eq' ? 'null' : 'notnull', value: '' });
    } else if ((m = new RegExp(`^(${PATH}) (eq|ne|gt|ge|lt|le) (${LIT})$`, 'i').exec(p)) && COMPARE.has(m[2].toLowerCase())) {
      filters.push({ field: m[1], op: m[2].toLowerCase() as FilterOp, value: unliteral(m[3]) });
    } else if ((m = new RegExp(`^(contains|startswith|endswith)\\((${PATH}),\\s*(${LIT})\\)$`, 'i').exec(p))) {
      filters.push({ field: m[2], op: m[1].toLowerCase() as FilterOp, value: unliteral(m[3]) });
    } else if ((m = new RegExp(`^substringof\\((${LIT}),\\s*(${PATH})\\)$`, 'i').exec(p))) {
      filters.push({ field: m[2], op: 'contains', value: unliteral(m[1]) });
    } else {
      return null;
    }
  }
  return { filters, match };
}

/** Parses $orderby back into sort rows. */
export function parseOrderby(orderby: string): ODataSort[] | null {
  const out: ODataSort[] = [];
  for (const part of splitTop(orderby, ',')) {
    const m = new RegExp(`^(${PATH})(?:\\s+(asc|desc))?$`, 'i').exec(part);
    if (!m) return null;
    out.push({ field: m[1], desc: (m[2] ?? '').toLowerCase() === 'desc' });
  }
  return out;
}
