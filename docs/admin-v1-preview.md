# Taxora Admin V1 – read-only preview

Route: /app/admin. This preview is disabled by default, does not alter accounting records, and has no impersonation, original file access, retry or persistent audit database.

## Enable only in isolated staging / local Development

- Use an existing authenticated user ID (UUID), not an email or a tenant role.
- Set `Admin__EnablePreview=true` and `Admin__UserIds=<uuid>[,<uuid>]` on the API. In non-Development the existing staging preview password gate must also be configured. Never enable on production.
- Sign in with email code at /app/admin. If using Google, sign in normally and then navigate directly to /app/admin.
- Removing the UUID denies subsequent requests, including existing cookie sessions.
- No migration required. API access emits structured actor ID, endpoint and trace ID logs; these are operational logs, not a durable audit trail.

## Acceptance checks before enabling

1. Feature off: admin endpoints return 404 even for an authenticated allowlisted account.
2. With feature enabled, anonymous API requests return 401 (after the staging Basic gate).
3. Authenticated company and agency users not on the allowlist return 403 for all four endpoints, irrespective of onboarding status.
4. Only the explicitly allowlisted user receives data. Check cache-control no-store.
5. Check paging and search, empty DB, excluded documents and both failure states. Compare aggregate counts to database. No original filenames, document content, contact information, raw exception data or storage keys returned.
6. Existing company and agency flows remain unchanged. Logout removes access. Revoke allowlist and verify an existing session loses access.
7. Test mobile layout and run npm build, dotnet build and existing checks.

Before production: dedicated stronger authentication / MFA and short-lived admin sessions, durable append-only audit with access review and retention, explicit deployment separation and security review. No production enablement in this change.
