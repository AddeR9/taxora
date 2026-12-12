export type AkarnetState = {
  status: 'not_connected' | 'pending_auth' | 'connected' | 'reauth_required';
  connected: boolean;
  sessionSaved: boolean;
  connectionId: string | null;
  lastExportedAt: string | null;
  note: string | null;
};
export type Report = { id: string; period: string; source: string; status: string; createdAt: string; hasFile: boolean };
export type ReportSummary = { shiftCount: number; paidCount: number; paidGross: number; paidNet: number; paidVat: number; bomCount: number; bomGross: number };
export type ReportDetails = { status: string; summary: ReportSummary | null; hasFile: boolean; manualUpload?: boolean };
export async function getReportDetails(id: string): Promise<ReportDetails> {
  return decode(await fetch(`/api/account/reports/${encodeURIComponent(id)}/details`, { credentials: "include", cache: "no-store" }));
}
export async function getReportSummary(id: string): Promise<ReportSummary> {
  return decode(await fetch(`/api/account/reports/${encodeURIComponent(id)}/summary`, { credentials: "include", cache: "no-store" }));
}
export type Notice = { id: string; message: string; createdAt: string; readAt: string | null };
export type SyncRunState = 'queued' | 'awaiting_login' | 'fetching' | 'validating' |
  'completed' | 'completed_empty' | 'failed';
export type SyncRun = {
  id: string; provider: string; period: string; trigger: string;
  state: SyncRunState; failureCode: string | null;
  createdAt: string; updatedAt: string; finishedAt: string | null;
};
export type SyncActivity = { run: SyncRun | null };


async function decode<T>(res: Response): Promise<T> {
  if (res.ok) return await res.json() as T;
  const data = await res.json().catch(() => ({})) as { message?: string };
  if (res.status === 429)
    throw new Error('För många startförsök på kort tid. Vänta en stund innan du försöker igen. Kontrollera först om en hämtning redan pågår.');
  throw new Error(data.message || `Fel vid begäran (${res.status}).`);
}
export async function getConnection(): Promise<AkarnetState> {
  return decode(await fetch('/api/account/akarnet', { credentials: 'include', cache: 'no-store' }));
}
export async function getReports(signal?: AbortSignal): Promise<Report[]> {
  return decode(await fetch('/api/account/reports', { credentials: 'include', cache: 'no-store', signal }));
}
export async function getSyncActivity(): Promise<SyncActivity> {
  return decode(await fetch('/api/account/sync/activity', { credentials: 'include', cache: 'no-store' }));
}
export async function getNotices(signal?: AbortSignal): Promise<Notice[]> {
  return decode(await fetch('/api/account/notifications', { credentials: 'include', cache: 'no-store', signal }));
}
export async function markNoticesRead(ids: string[]): Promise<{ readAt: string }> {
  const csrf = await csrfToken();
  return decode(await fetch('/api/account/notifications/read', { method: 'POST', credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': csrf }, body: JSON.stringify(ids) }));
}
export function reportDownloadUrl(reportId: string): string {
  return `/api/account/reports/${encodeURIComponent(reportId)}/file`;
}

export async function startAkarnetLogin(): Promise<{ runId: string; status: string; message: string }> {
  const csrf = await decode<{token: string}>(await fetch('/api/auth/csrf', {
    credentials: 'include', cache: 'no-store'
  }));
  return decode(await fetch('/api/account/akarnet/start', {
    method: 'POST', credentials: 'include',
    headers: { 'X-Taxora-CSRF': csrf.token, 'Content-Type': 'application/json' },
    body: '{}'
  }));
}

/** A historical report request is accepted by the server only for a closed
 *  month within the current + two preceding Swedish calendar years. */
export async function collectAkarnetMonth(period: string): Promise<{ runId: string; period: string; message: string }> {
  const csrf = await decode<{ token: string }>(await fetch('/api/auth/csrf', {
    credentials: 'include', cache: 'no-store'
  }));
  return decode(await fetch('/api/account/akarnet/collect', {
    method: 'POST', credentials: 'include',
    headers: { 'X-Taxora-CSRF': csrf.token, 'Content-Type': 'application/json' },
    body: JSON.stringify({ period })
  }));
}

export async function requestAkarnet(): Promise<{ status: string; message: string }> {
  const csrf = await decode<{token:string}>(await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' }));
  return decode(await fetch('/api/account/akarnet/request', {
    method: 'POST', credentials: 'include',
    headers: { 'X-Taxora-CSRF': csrf.token, 'Content-Type': 'application/json' },
    body: '{}'
  }));
}

export async function cloudLoginConfig(): Promise<{ enabled: boolean }> {
  return decode(await fetch('/api/account/akarnet/cloud-login/config',
    { credentials: 'include', cache: 'no-store' }));
}
async function csrfToken(): Promise<string> {
  const data = await decode<{ token: string }>(await fetch('/api/auth/csrf',
    { credentials: 'include', cache: 'no-store' }));
  return data.token;
}
async function cloudPost<T>(path: string, payload: object): Promise<T> {
  return decode(await fetch('/api/account/akarnet/cloud-login/' + path, {
    method: 'POST', credentials: 'include', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': await csrfToken() },
    body: JSON.stringify(payload)
  }));
}
export async function cloudLoginStart(device: 'mobile' | 'desktop', viewport: { width: number; height: number }): Promise<{ sessionId: string; expiresAt: string }> {
  return cloudPost('start', { device, ...viewport });
}
export async function cloudLoginScreen(sessionId: string): Promise<Blob> {
  const res = await fetch('/api/account/akarnet/cloud-login/screenshot?sessionId=' +
    encodeURIComponent(sessionId), { credentials: 'include', cache: 'no-store' });
  if (!res.ok) {
    const data = await res.json().catch(() => ({})) as { message?: string };
    const failure = new Error(data.message || (res.status === 404
      ? 'Åkarnet-sessionen har stängts. Avbryt och starta en ny anslutning.'
      : 'Åkarnet-fönstret kunde inte visas. Försök ansluta igen.'));
    Object.assign(failure, { httpStatus: res.status });
    throw failure;
  }
  return res.blob();
}
export async function cloudLoginAction(sessionId: string,
  action: { kind: 'click'; x: number; y: number } |
    { kind: 'type'; text: string } | { kind: 'key'; key: string } |
    { kind: 'scroll'; deltaY: number }): Promise<void> {
  await cloudPost('action', { sessionId, ...action });
}
export async function cloudLoginFinish(sessionId: string): Promise<{ status: string }> {
  return cloudPost('finish', { sessionId });
}
export async function cloudLoginClose(sessionId: string): Promise<void> {
  await cloudPost('close', { sessionId });
}

export async function collectAkarnetCloudMonth(period: string): Promise<{
  runId: string; period: string; message: string
}> {
  const csrf = await csrfToken();
  return decode(await fetch('/api/account/akarnet/cloud-sync/collect', {
    method: 'POST', credentials: 'include', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': csrf },
    body: JSON.stringify({ period })
  }));
}
