export type ReportSyncJob = {
  id: string;
  period: string;
  source: string;
  status: 'queued' | 'running' | 'reauth_required' | 'awaiting_connection' |
    'failed' | 'completed' | 'completed_empty';
  requestSource: 'manual' | 'scheduled';
  requestedAt: string;
  updatedAt: string;
  attemptCount: number;
  lastErrorCode: string | null;
};

async function response<T>(res: Response): Promise<T> {
  if (res.ok) return await res.json() as T;
  const err = await res.json().catch(() => ({})) as { message?: string };
  throw new Error(err.message || `Kunde inte hantera rapportbegäran (${res.status}).`);
}

export async function getReportJobs(): Promise<ReportSyncJob[]> {
  return response(await fetch('/api/account/reports/requests', {
    credentials: 'include', cache: 'no-store'
  }));
}

export async function requestHistoricalMonth(period: string):
  Promise<{ period: string; status: string; message: string }> {
  const { token } = await response<{ token: string }>(
    await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' })
  );
  return response(await fetch('/api/account/reports/requests', {
    method: 'POST',
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
      'X-Taxora-CSRF': token
    },
    body: JSON.stringify({ period })
  }));
}
