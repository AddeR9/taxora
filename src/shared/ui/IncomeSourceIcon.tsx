const images: Record<string, string> = { akarnet: '/sources/akarnet.webp', cabman: '/sources/cabman.png', cabmandata: '/sources/cabman.png' };
export function IncomeSourceIcon({ source }: { source?: string }) {
  const key = (source ?? '').toLowerCase().replace(/å/g, 'a').replace(/[^a-z]/g, '');
  const image = images[key];
  return <span className={'taxora-source-icon taxora-source-' + (image ? 'image' : key === 'uber' || key === 'bolt' ? key : 'default')} aria-hidden="true">
    {image ? <img src={image} alt="" /> : key === 'uber' || key === 'bolt' ? <span>{key === 'uber' ? 'U' : 'B'}</span> : key === 'novacab' ? <span>N</span> : <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7"><path d="M6 3h8l4 4v14H6zM14 3v5h4M9 13h6m-6 4h6"/></svg>}
  </span>;
}
