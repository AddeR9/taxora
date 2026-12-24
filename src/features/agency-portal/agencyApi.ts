export type AgencyNotice={groupKey:string;kind:'documents'|'report'|'request';period:string|null;count:number;unreadCount:number;createdAt:string;customerName:string;organizationId:string|null;customerId:string|null;linkStatus:string};
export type AgencyNoticePage={through:string;unreadCount:number;total:number;rows:AgencyNotice[]};
export type AgencyNoticePreferences={requests:boolean;reports:boolean;documents:boolean};
export type ReviewQueueKind = 'all' | 'receipt' | 'invoice' | 'other' | 'report';
export type ReviewQueueRow = { id:string; organizationId:string; customerId:string; customerName:string; kind:string; period:string|null; fileName:string; supplier:string|null; grossAmount:number|null; currency:string|null; createdAt:string; placement?:string|null };
export type ReviewQueuePage = { summary:{receipt:number;invoice:number;other:number;report:number;documents:number}; total:number; rows:ReviewQueueRow[] };
export type AgencyMonthRow = { organizationId: string; reportState: 'missing' | 'received' | 'failed' | 'pending'; reportCount: number; receivedCount: number; total: number; reviewed: number; posted: number; analyzing: number; toReview: number };
export type DirectoryAgency = { id: string; name: string; organizationNumber: string };
export type MyAgency = { id: string; name: string; directoryStatus: 'pending_review' | 'approved'; role: string };
export type AgencySelection = {
  status: 'none' | 'pending_agency' | 'pending_email' | 'active';
  linkId?: string;
  agencyName?: string | null;
  invitedEmail?: string | null;
  createdAt?: string;
};
export type AgencyInboxItem = { id: string; customerEmail: string; companyName: string | null; contactName: string; status: string; agencyId: string | null; createdAt: string };
export type AgencyClient = { userId: string; email: string; contactName: string; agencyId: string; organizationId: string; organizationName: string };
export type CustomerAgencyInvitation = { id: string; agencyId: string; agencyName: string; directoryStatus: string; createdAt: string };
export type OutgoingCustomerInvitation = { id: string; agencyId: string; email: string; createdAt: string };
export type AgencyClientReport = { id: string; period: string; source: string; status: string; createdAt: string };

async function json<T>(res: Response): Promise<T> {
  if (res.ok) return res.json() as Promise<T>;
  const data = await res.json().catch(() => ({})) as { message?: string };
  throw new Error(data.message || `Serverfel (${res.status})`);
}
async function get<T>(url: string, signal?: AbortSignal): Promise<T> {
  return json<T>(await fetch(url, { credentials: 'include', cache: 'no-store', signal }));
}
async function post<T>(url: string, body: unknown = {}): Promise<T> {
  const { token } = await get<{ token: string }>('/api/auth/csrf');
  return json<T>(await fetch(url, {
    method: 'POST', credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': token },
    body: JSON.stringify(body),
  }));
}
export const agencyApi = {
  notifications: (unread=true,page=0) => get<AgencyNoticePage>('/api/agencies/notifications?'+new URLSearchParams({unread:String(unread),page:String(page)})),
  readNotifications: (through:string,groupKey:string|null=null) => post<{count:number}>('/api/agencies/notifications/read',{through,groupKey}),
  noticePreferences: () => get<AgencyNoticePreferences>('/api/agencies/notifications/preferences'),
  saveNoticePreferences: (value:AgencyNoticePreferences) => post<AgencyNoticePreferences>('/api/agencies/notifications/preferences',value),
  directory: () => get<DirectoryAgency[]>('/api/agencies/directory'),
  selection: (signal?: AbortSignal) => get<AgencySelection>('/api/account/agency', signal),
  mine: () => get<MyAgency[]>('/api/agencies/mine'),
  inbox: () => get<AgencyInboxItem[]>('/api/agencies/inbox'),
  reviewQueue: (month: string, kind: ReviewQueueKind, search: string, page: number) =>
    get<ReviewQueuePage>('/api/agencies/review-queue?' + new URLSearchParams({month,kind,search,page:String(page)})),
  monthlyOverview: (month: string) => get<AgencyMonthRow[]>('/api/agencies/clients/monthly-overview?month=' + encodeURIComponent(month)),
  clients: () => get<AgencyClient[]>('/api/agencies/clients'),
  outgoing: () => get<OutgoingCustomerInvitation[]>('/api/agencies/outgoing-invitations'),
  inviteCustomer: (agencyId: string, email: string) => post<{ message: string }>(`/api/agencies/${encodeURIComponent(agencyId)}/invite-customer`, { email }),
  cancelCustomerInvitation: (id: string) => post<{ message: string }>(`/api/agencies/invitations/${encodeURIComponent(id)}/cancel`),
  incoming: () => get<CustomerAgencyInvitation[]>('/api/account/agency/invitations'),
  acceptCustomerInvitation: (id: string) => post<{ message: string }>(`/api/account/agency/invitations/${encodeURIComponent(id)}/accept`),
  declineCustomerInvitation: (id: string) => post<{ message: string }>(`/api/account/agency/invitations/${encodeURIComponent(id)}/decline`),
  reports: (userId: string) => get<AgencyClientReport[]>(`/api/agencies/clients/${encodeURIComponent(userId)}/reports`),
  create: (name: string, organizationNumber: string) => post<{ message: string }>('/api/agencies/create', { name, organizationNumber }),
  select: (agencyId: string) => post<{ message: string }>('/api/account/agency/select', { agencyId }),
  invite: (email: string) => post<{ message: string }>('/api/account/agency/invite-email', { email }),
  revoke: () => post<{ message: string }>('/api/account/agency/revoke'),
  accept: (id: string, agencyId: string) => post<{ message: string }>(`/api/agencies/requests/${encodeURIComponent(id)}/accept`, { agencyId }),
  decline: (id: string) => post<{ message: string }>(`/api/agencies/requests/${encodeURIComponent(id)}/decline`),
};
