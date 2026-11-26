export type AccountProfile = {
  email: string;
  companyName: string;
  firstName: string | null;
  lastName: string | null;
  phoneNumber: string | null;
  organizationNumber: string | null;
  canEditCompany: boolean;
  complete: boolean;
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

export type ProfilePortal = 'taxi' | 'agency';
export type ProfileInput = { companyName: string; firstName: string; lastName: string; phoneNumber: string; organizationNumber: string };

export async function getAccountProfile(portal: ProfilePortal = 'taxi'): Promise<AccountProfile> {
  return parse(await fetch(`/api/account/profile?portal=${portal}`, { credentials: 'include', cache: 'no-store' }));
}

export async function saveAccountProfile(input: ProfileInput, portal: ProfilePortal = 'taxi'): Promise<AccountProfile> {
  return parse(await fetch(`/api/account/profile?portal=${portal}`, {
    method: 'PUT', credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': await csrfToken() },
    body: JSON.stringify(input)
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
