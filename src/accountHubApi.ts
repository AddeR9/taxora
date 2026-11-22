export type AccountProfile = {
  email: string;
  companyName: string;
  firstName: string | null;
  lastName: string | null;
};

export type ReportingCenterProvider = {
  id: string;
  name: string;
  description: string;
  canPrepareConnection: boolean;
  status: string;
  connected: boolean;
};

export type ReportingCenterOverview = {
  selectedProviderId: string | null;
  providers: ReportingCenterProvider[];
};

async function parse<T>(response: Response): Promise<T> {
  if (response.ok) return response.json() as Promise<T>;
  const body = await response.json().catch(() => ({})) as { message?: string };
  throw new Error(body.message || `Begäran misslyckades (${response.status}).`);
}

async function csrfToken(): Promise<string> {
  const result = await parse<{ token: string }>(
    await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' })
  );
  return result.token;
}

export async function getAccountProfile(): Promise<AccountProfile> {
  return parse(await fetch('/api/account/profile', { credentials: 'include', cache: 'no-store' }));
}

export async function saveAccountProfile(companyName: string, firstName: string, lastName: string): Promise<AccountProfile> {
  return parse(await fetch('/api/account/profile', {
    method: 'PUT', credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': await csrfToken() },
    body: JSON.stringify({ companyName, firstName, lastName })
  }));
}

export async function getReportingCenters(): Promise<ReportingCenterOverview> {
  return parse(await fetch('/api/account/reporting-centers', {
    credentials: 'include', cache: 'no-store'
  }));
}

export async function selectReportingCenter(providerId: string):
  Promise<{ selectedProviderId: string; message: string }> {
  return parse(await fetch('/api/account/reporting-centers/select', {
    method: 'POST', credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': await csrfToken() },
    body: JSON.stringify({ providerId })
  }));
}
