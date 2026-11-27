export type AuthUser = { id: string; email: string; googleLinked: boolean };
export type AuthConfig = { googleEnabled: boolean; emailEnabled: boolean };

let csrfToken: string | null = null;

async function unwrap(response: Response) {
  if (response.ok) return response.json();
  let message = `Ett fel inträffade (${response.status}).`;
  try {
    const body = await response.json();
    message = body.message ?? body.detail ?? message;
  } catch { /* not JSON */ }
  throw new Error(message);
}

async function getCsrf(): Promise<string> {
  if (!csrfToken) {
    const response = await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' });
    const data = await unwrap(response) as { token: string };
    csrfToken = data.token;
  }
  return csrfToken;
}

async function post<T>(path: string, body: object = {}): Promise<T> {
  const token = await getCsrf();
  const response = await fetch(path, {
    method: 'POST',
    credentials: 'include',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': token },
    body: JSON.stringify(body),
  });
  return unwrap(response) as Promise<T>;
}

export async function loadAuthConfig(): Promise<AuthConfig> {
  const response = await fetch('/api/auth/config', { credentials: 'include', cache: 'no-store' });
  return unwrap(response) as Promise<AuthConfig>;
}

export async function loadMe(): Promise<AuthUser | null> {
  const response = await fetch('/api/auth/me', { credentials: 'include', cache: 'no-store' });
  const result = await unwrap(response) as { authenticated: boolean; user?: AuthUser };
  return result.authenticated ? (result.user ?? null) : null;
}

export type EmailCodeResult = { sent: boolean; retryAfterSeconds: number; message: string };
export async function sendEmailCode(email: string): Promise<EmailCodeResult> {
  const token = await getCsrf();
  const response = await fetch('/api/auth/email/start', {
    method: 'POST', credentials: 'include', cache: 'no-store',
    headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': token },
    body: JSON.stringify({ email }),
  });
  if (response.status === 429) {
    const body = await response.json().catch(() => ({}));
    const retry = Number(body.retryAfterSeconds ?? response.headers.get('Retry-After') ?? 60);
    return { sent: false, retryAfterSeconds: Number.isFinite(retry) ? Math.max(1, Math.min(3600, Math.ceil(retry))) : 60,
      message: body.message ?? 'För många försök. Ingen ny kod skickades.' };
  }
  return unwrap(response) as Promise<EmailCodeResult>;
}

export async function verifyEmailCode(email: string, code: string): Promise<AuthUser> {
  const result = await post<{ authenticated: true; user: AuthUser }>('/api/auth/email/verify', { email, code });
  csrfToken = null; // Identity changed; obtain a fresh antiforgery token for the new session.
  return result.user;
}

export async function logout(): Promise<void> {
  await post('/api/auth/logout');
  csrfToken = null;
}

export function startGoogleLogin(): void {
  window.location.assign('/api/auth/google/start');
}

export function startGoogleLink(): void {
  window.location.assign('/api/auth/google/link');
}
