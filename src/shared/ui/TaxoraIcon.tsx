import '@/shared/ui/taxoraIcons.css';

// Presentation-only vocabulary: never infer a posting or payment from an icon.
const glyphs = {
  fuel: <><rect x="3" y="3" width="11" height="18" rx="2"/><path d="M3 10h11M14 13h2a2 2 0 0 1 2 2v3a2 2 0 0 0 4 0v-7l-4-4M19 8v3l3 2M2 21h14"/></>,
  repair: <path d="M14 6a5 5 0 0 0-6 6L3 17a3 3 0 0 0 4 4l5-5a5 5 0 0 0 6-6l-4 4-4-4 4-4Z"/>,
  wash: <><path d="m3 15 2-5h14l2 5v5h-3v-2H6v2H3v-5Zm0 0h18M8 3l-1 2m5-3v3m5-2 1 2M7 16h1m8 0h1"/></>,
  tyre: <><circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="4"/><path d="M12 3v3m0 12v3M3 12h3m12 0h3"/></>,
  insurance: <><path d="M12 3 4 6v6c0 5 4 8 8 10 4-2 8-5 8-10V6l-8-3Z"/><path d="m8 12 3 3 5-6"/></>,
  phone: <><rect x="6" y="2" width="12" height="20" rx="2"/><path d="M10 18h4"/></>,
  parking: <><rect x="3" y="3" width="18" height="18" rx="3"/><path d="M9 17V7h4a3 3 0 0 1 0 6H9"/></>,
  vehicleTax: <><path d="m3 13 2-5h14l2 5v6H3v-6Zm0 0h18M6 16h2m8 0h2M6 19v2m12-2v2"/></>,
  clock: <><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></>,
  calendar: <><rect x="3" y="5" width="18" height="16" rx="2"/><path d="M7 3v4m10-4v4M3 10h18"/></>,
  card: <><rect x="2" y="5" width="20" height="14" rx="2"/><path d="M2 10h20M6 15h4"/></>,
  person: <><circle cx="12" cy="7" r="4"/><path d="M4 21a8 8 0 0 1 16 0Z"/></>,
  confirmed: <><circle cx="12" cy="12" r="9"/><path d="m8 12 3 3 5-6"/></>,
  finance: <><rect x="3" y="5" width="18" height="14" rx="2"/><circle cx="12" cy="12" r="3"/><path d="M6 12h.01M18 12h.01"/></>,
  charging: <path d="m13 2-9 12h7l-1 8 10-12h-7l1-8Z"/>,
  inspection: <><rect x="5" y="4" width="14" height="17" rx="2"/><path d="M9 4V2h6v2m-6 9 2 2 4-5"/></>,
  bank: <><path d="M3 9 12 3l9 6H3ZM3 21h18M5 10v8m5-8v8m4-8v8m5-8v8M3 18h18"/></>,
  match: <path d="M3 8h17m-4-4 4 4-4 4M21 16H4m4-4-4 4 4 4"/>,
  unlinked: <path d="M3 8h7m4 0h6m-4-4 4 4-4 4M21 16h-7m-4 0H4m4-4-4 4 4 4M12 5v14"/>,
  document: <><path d="M6 3h8l4 4v14H6zM14 3v5h4M9 13h6m-6 4h6"/></>,
  upload: <><path d="M7 17H6a4 4 0 0 1-.8-7.9A6.5 6.5 0 0 1 17.8 8 4.5 4.5 0 0 1 18 17h-1M12 20V10m-4 4 4-4 4 4"/></>,
  camera: <><path d="M4 6h4l2-3h4l2 3h4a2 2 0 0 1 2 2v11H2V8a2 2 0 0 1 2-2Z"/><circle cx="12" cy="12" r="4"/></>,
  home: <><path d="m3 10 9-7 9 7v11H3Z"/><path d="M9 21v-7h6v7"/></>,
  book: <><path d="M12 5v16M3 4h6a3 3 0 0 1 3 3 3 3 0 0 1 3-3h6v16h-6a3 3 0 0 0-3 1 3 3 0 0 0-3-1H3Z"/></>,
  settings: <><circle cx="12" cy="12" r="3"/><path d="M10 3h4l.6 2.3 2 .9 2.2-1.1 2.8 2.8-1.1 2.2.9 2L23 13v2l-2.6.7-.9 2 1.1 2.2-2.8 2.8-2.2-1.1-2 .9L13 24h-2l-.6-2.5-2-.9-2.2 1.1-2.8-2.8 1.1-2.2-.9-2L1 14v-2l2.6-.7.9-2-1.1-2.2 2.8-2.8 2.2 1.1 2-.9Z" transform="translate(0 -1) scale(1 .96)"/></>,
  plus: <path d="M12 5v14M5 12h14"/>,
  more: <><circle cx="12" cy="5" r="1" fill="currentColor"/><circle cx="12" cy="12" r="1" fill="currentColor"/><circle cx="12" cy="19" r="1" fill="currentColor"/></>,
  edit: <path d="m14 5 5 5M4 20l5-1L20 8l-5-5L4 14z"/>,
  split: <path d="M12 21v-8m0 0 7-7m-7 7L5 6m0 5V6h5m4 0h5v5"/>,
  remove: <path d="M4 7h16M9 7V4h6v3m3 0-1 14H7L6 7m4 4v6m4-6v6"/>,
  undo: <path d="M9 14 4 9l5-5M4 9h10a6 6 0 0 1 0 12h-3"/>,
  download: <path d="M12 3v12m-5-5 5 5 5-5M4 17v4h16v-4"/>,
} as const;

export type TaxoraIconName = keyof typeof glyphs;
export function TaxoraIcon({name,size=20}:{name:TaxoraIconName;size?:number}) {
  return <svg className="taxora-icon" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" focusable="false">{glyphs[name]}</svg>;
}

// Both server read models use different identifiers for the same visual category.
// Ambiguous and unknown categories deliberately use a neutral document glyph.
const categoryIcons: Partial<Record<string,TaxoraIconName>> = {
  vehicle_tax_or_fee:'vehicleTax',fuel:'fuel',petrol:'fuel',diesel:'fuel',charging:'charging',
  service:'repair',vehicle_repair:'repair',service_or_parts:'repair',
  car_wash:'wash',vehicle_wash:'wash',tyres:'tyre',
  insurance:'insurance',vehicle_insurance:'insurance',telephony:'phone',mobile_phone:'phone',
  parking:'parking',inspection:'inspection',financing:'finance',vehicle_lease:'finance',
};
export function CostCategoryIcon({category}:{category?:string|null}) {
  const name=category && Object.prototype.hasOwnProperty.call(categoryIcons,category) ? categoryIcons[category] ?? 'document' : 'document';
  return <span className={'taxora-cost-icon taxora-cost-icon-'+name}><TaxoraIcon name={name}/></span>;
}
