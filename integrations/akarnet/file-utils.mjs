import path from 'node:path';

export function validPeriod(value) {
  return typeof value === 'string' && /^20\d{2}-(0[1-9]|1[0-2])$/.test(value);
}

export function isAkarnetUrl(value) {
  try {
    const url = new URL(value);
    return url.protocol === 'https:' &&
      (url.hostname === 'akarnet.se' || url.hostname.endsWith('.akarnet.se'));
  } catch {
    return false;
  }
}

const permittedExtensions = new Set([
  '.pdf', '.csv', '.xlsx', '.xls', '.xml', '.txt', '.zip', '.sie', '.sie4'
]);

export function allowedExtension(filename) {
  const ext = path.extname(filename).toLowerCase();
  return permittedExtensions.has(ext) ? ext : null;
}
