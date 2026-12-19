import { parseHeaders, type FieldType } from './dataSources';

/** A scalar (or complex) property of an entity type. */
export interface EdmProperty {
  name: string;
  /** EDM type as written in $metadata, e.g. "Edm.String", "Edm.Decimal", "NS.Address". */
  type: string;
  /** How the report treats the value. Complex and collection properties are 'object'. */
  kind: FieldType;
  nullable: boolean;
}

/** A link to a related entity (or a collection of them). */
export interface EdmNavigation {
  name: string;
  /** Full name of the target entity type. */
  target: string;
  /** True for one-to-many links: their rows are arrays, which reports can't show as fields. */
  collection: boolean;
}

export interface EdmEntityType {
  /** Namespace-qualified name, e.g. "TesingBackend.Models.Employees". */
  fullName: string;
  name: string;
  keys: string[];
  properties: EdmProperty[];
  navigations: EdmNavigation[];
}

export interface EdmEntitySet {
  name: string;
  /** Full name of the entity type. */
  entityType: string;
}

export interface ODataMetadata {
  /** 4 for OData v4, 2 for v2/v3 (they share the query syntax used here). */
  version: 2 | 4;
  entitySets: EdmEntitySet[];
  /** Entity types by full name (and by alias-qualified name). */
  types: Map<string, EdmEntityType>;
}

/** Maps an EDM primitive type to the report's field type. */
export function edmKind(type: string): FieldType {
  if (/^Collection\(/.test(type)) return 'object';
  switch (type.replace(/^Edm\./, '')) {
    case 'Int16':
    case 'Int32':
    case 'Int64':
    case 'Byte':
    case 'SByte':
    case 'Decimal':
    case 'Double':
    case 'Single':
      return 'number';
    case 'Boolean':
      return 'boolean';
    case 'DateTime':
    case 'DateTimeOffset':
    case 'Date':
      return 'date';
    case 'String':
    case 'Guid':
    case 'TimeOfDay':
    case 'Time':
    case 'Duration':
      return 'string';
    default:
      return type.startsWith('Edm.') ? 'string' : 'object';
  }
}

const attr = (el: Element, name: string) => el.getAttribute(name) ?? '';
const children = (el: Element, local: string) => [...el.children].filter((c) => c.localName === local);
const all = (root: Document | Element, local: string) => [...root.getElementsByTagNameNS('*', local)];

/** Parses a $metadata (CSDL) document. Supports OData v4 and v2/v3, including v2 associations and base types. */
export function parseODataMetadata(xmlText: string): ODataMetadata {
  const xml = new DOMParser().parseFromString(xmlText, 'application/xml');
  if (xml.getElementsByTagName('parsererror').length) throw new Error('The $metadata response is not valid XML');
  const edmx = all(xml, 'Edmx')[0];
  if (!edmx) throw new Error('The response is not an OData $metadata document');
  const version: 2 | 4 = attr(edmx, 'Version').startsWith('4') ? 4 : 2;

  const raw = new Map<string, { el: Element; ns: string; alias: string }>();
  const complex = new Set<string>();
  const associations = new Map<string, Element>();
  const aliases = new Map<string, string>(); // alias → namespace

  for (const schema of all(xml, 'Schema')) {
    const ns = attr(schema, 'Namespace');
    const alias = attr(schema, 'Alias');
    if (alias) aliases.set(alias, ns);
    for (const t of children(schema, 'EntityType')) raw.set(`${ns}.${attr(t, 'Name')}`, { el: t, ns, alias });
    for (const t of children(schema, 'ComplexType')) complex.add(`${ns}.${attr(t, 'Name')}`);
    for (const a of children(schema, 'Association')) associations.set(`${ns}.${attr(a, 'Name')}`, a);
  }

  /** Resolves "Alias.Name" to "Namespace.Name". */
  const full = (name: string) => {
    const i = name.lastIndexOf('.');
    const ns = aliases.get(name.slice(0, i));
    return ns ? `${ns}.${name.slice(i + 1)}` : name;
  };

  const types = new Map<string, EdmEntityType>();
  const build = (fullName: string, seen = new Set<string>()): EdmEntityType | undefined => {
    if (types.has(fullName)) return types.get(fullName);
    const entry = raw.get(fullName);
    if (!entry || seen.has(fullName)) return undefined;
    seen.add(fullName);
    const { el } = entry;
    const base = attr(el, 'BaseType') ? build(full(attr(el, 'BaseType')), seen) : undefined;

    const properties: EdmProperty[] = [...(base?.properties ?? [])];
    for (const p of children(el, 'Property')) {
      const type = attr(p, 'Type');
      const kind = complex.has(full(type)) ? 'object' : edmKind(type);
      properties.push({ name: attr(p, 'Name'), type, kind, nullable: attr(p, 'Nullable') !== 'false' });
    }

    const navigations: EdmNavigation[] = [...(base?.navigations ?? [])];
    for (const n of children(el, 'NavigationProperty')) {
      let target = attr(n, 'Type');
      let collection = false;
      if (target) {
        // v4: Type="NS.Order" or Type="Collection(NS.Order)"
        const m = /^Collection\((.+)\)$/.exec(target);
        if (m) {
          collection = true;
          target = m[1];
        }
      } else {
        // v2: Relationship + ToRole point at an Association end.
        const assoc = associations.get(full(attr(n, 'Relationship')));
        const end = assoc && children(assoc, 'End').find((e) => attr(e, 'Role') === attr(n, 'ToRole'));
        if (!end) continue;
        target = attr(end, 'Type');
        collection = attr(end, 'Multiplicity') === '*';
      }
      navigations.push({ name: attr(n, 'Name'), target: full(target), collection });
    }

    const keyEl = children(el, 'Key')[0];
    const keys = keyEl ? children(keyEl, 'PropertyRef').map((r) => attr(r, 'Name')) : base?.keys ?? [];
    const type: EdmEntityType = { fullName, name: attr(el, 'Name'), keys, properties, navigations };
    types.set(fullName, type);
    if (entry.alias) types.set(`${entry.alias}.${type.name}`, type);
    return type;
  };
  for (const name of raw.keys()) build(name);

  const entitySets: EdmEntitySet[] = all(xml, 'EntitySet')
    .map((s) => ({ name: attr(s, 'Name'), entityType: full(attr(s, 'EntityType')) }))
    .filter((s) => s.name && types.has(s.entityType));

  return { version, entitySets, types };
}

export interface LoadedMetadata {
  metadata: ODataMetadata;
  /** The service root the metadata was found at. */
  serviceUrl: string;
  /** When the given URL pointed at an entity set (…/odata/Orders), that set's name. */
  entitySet: string;
}

/**
 * Fetches and parses `<service>/$metadata`. The URL may be the service root, the $metadata URL itself,
 * or an entity-set URL (…/odata/Orders?$top=5): the set is split off and returned.
 */
export async function loadODataMetadata(url: string, headersText = ''): Promise<LoadedMetadata> {
  let base = url.trim().split('?')[0].replace(/\/+$/, '').replace(/\/\$metadata$/i, '');
  if (!base) throw new Error('Enter the OData service URL');
  const headers = { Accept: 'application/xml', ...parseHeaders(headersText) };

  const tryFetch = async (root: string) => {
    const res = await fetch(`${root}/$metadata`, { headers });
    if (!res.ok) throw new Error(`HTTP ${res.status} ${res.statusText} — ${root}/$metadata`);
    return parseODataMetadata(await res.text());
  };

  try {
    return { metadata: await tryFetch(base), serviceUrl: base, entitySet: '' };
  } catch (first) {
    // Maybe the URL is an entity set: retry one level up.
    const cut = base.lastIndexOf('/');
    const last = decodeURIComponent(base.slice(cut + 1)).replace(/\(.*\)$/, '');
    const parent = base.slice(0, cut);
    if (cut <= base.indexOf('//') + 1 || !last) throw first;
    try {
      const metadata = await tryFetch(parent);
      const set = metadata.entitySets.find((s) => s.name === last);
      if (!set) throw first;
      return { metadata, serviceUrl: parent, entitySet: set.name };
    } catch {
      throw first;
    }
  }
}

/** The entity type behind an entity set. */
export function entityTypeOf(md: ODataMetadata, entitySet: string): EdmEntityType | undefined {
  const set = md.entitySets.find((s) => s.name === entitySet);
  return set ? md.types.get(set.entityType) : undefined;
}

/** Resolves a "nav/nav/prop" path to its property, following single-valued navigation properties. */
export function resolvePath(md: ODataMetadata, type: EdmEntityType | undefined, path: string): EdmProperty | undefined {
  const parts = path.split('/');
  let t = type;
  for (const nav of parts.slice(0, -1)) {
    const n = t?.navigations.find((x) => x.name === nav);
    if (!n || n.collection) return undefined;
    t = md.types.get(n.target);
  }
  return t?.properties.find((p) => p.name === parts[parts.length - 1]);
}
