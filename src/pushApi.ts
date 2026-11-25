async function json<T>(response: Response): Promise<T> {
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data.message || 'Notisåtgärden misslyckades.');
  return data as T;
}
async function get<T>(path: string) {
  return json<T>(await fetch(path, { credentials: 'include', cache: 'no-store' }));
}
async function post<T>(path: string, body: unknown) {
  const { token } = await get<{ token: string }>('/api/auth/csrf');
  return json<T>(await fetch(path, { method: 'POST', credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': token },
    body: JSON.stringify(body) }));
}
export const pushApi = {
  config: () => get<{ enabled: boolean; publicKey: string }>('/api/account/push/config'),
  subscribe: (subscription: PushSubscription) => post<{ message: string }>('/api/account/push/subscribe', subscription.toJSON()),
  unsubscribe: (endpoint: string) => post<{ message: string }>('/api/account/push/unsubscribe', { endpoint }),
  status: (endpoint: string) => post<{ subscribed: boolean }>('/api/account/push/status', { endpoint }),
  remind: (userId: string, organizationId: string, month: string) => post<{ message: string; retryAt: string }>(`/api/agencies/clients/${encodeURIComponent(userId)}/remind`, { organizationId, month })
};
export function supportedPush() {
  return window.isSecureContext && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
}
export async function pushRegistration() {
  const registration = await navigator.serviceWorker.getRegistration('/');
  if (!registration?.active) throw new Error('Öppna Taxora igen när appen har uppdaterats.');
  return registration;
}
export async function disconnectPush() {
  if (!supportedPush()) return;
  const registration = await navigator.serviceWorker.getRegistration('/');
  const subscription = await registration?.pushManager.getSubscription();
  if (subscription) {
    // Remove the browser endpoint as well as the authenticated server association.
    await pushApi.unsubscribe(subscription.endpoint);
    await subscription.unsubscribe();
  }
}
