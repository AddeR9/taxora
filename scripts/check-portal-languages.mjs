// Lightweight parity guard for Taxora's two deliberately supported portal languages.
// Runs with Node only; no new runtime dependencies.
import { readFileSync } from 'node:fs';

const source = readFileSync('src/portalI18n.tsx', 'utf8');
function dictionary(name) {
  const match = source.match(new RegExp(`const ${name}: Dictionary = \\{([\\s\\S]*?)\\n\\};`));
  if (!match) throw new Error(`Missing ${name} dictionary`);
  const keys = [...match[1].matchAll(/^\s*'([^']+)':/gm)].map(m => m[1]);
  const unique = new Set(keys);
  if (unique.size !== keys.length) throw new Error(`Duplicate keys in ${name}`);
  return unique;
}
const sv = dictionary('sv'), en = dictionary('en');
const missingEn = [...sv].filter(key => !en.has(key));
const missingSv = [...en].filter(key => !sv.has(key));
if (missingEn.length || missingSv.length) throw new Error(
  `Language parity mismatch: missing English ${missingEn.join(', ')} / missing Swedish ${missingSv.join(', ')}`
);
for (const path of [
  'src/Portal.tsx', 'src/AccountProfileCard.tsx',
  'src/ReportingCenterCard.tsx', 'src/MonthlyReports.tsx',
  'src/HistoricalReportRequest.tsx', 'src/AgencyHub.tsx'
]) {
  const content = readFileSync(path, 'utf8');
  for (const match of content.matchAll(/(?:\bt|translatePortal)\('([^']+)'/g)) {
    if (!sv.has(match[1])) throw new Error(`Missing translation key ${match[1]} in ${path}`);
  }
}
console.log(`Verified ${sv.size} Swedish/English keys and usage in portal components.`);
