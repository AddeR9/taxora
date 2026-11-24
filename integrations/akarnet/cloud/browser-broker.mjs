// Internal server-side broker core. NOT a public API or a deployable login endpoint.
// Trusted API must check Taxora auth/CSRF and redeem grants with PostgreSQL CAS.
// Browser screenshots and keystrokes require a separately audited TLS transport.
import { randomBytes } from 'node:crypto';
import { extractAuthenticatedEmail } from '../identity.mjs';
import { filterAkarnetSession } from './session-identity.mjs';

const isAkarnet = value => {
  try {
    const u = new URL(value);
    return u.protocol === 'https:' && (u.hostname === 'akarnet.se' ||
      u.hostname.endsWith('.akarnet.se')) && !u.username && !u.password;
  } catch { return false; }
};
// Only domains explicitly reviewed and configured by Taxora operators may
// participate in the temporary external login flow. Never accept wildcards,
// non-HTTPS URLs or user-controlled destinations.
const isAllowedLoginUrl = (value, authHosts) => {
  if (isAkarnet(value)) return true;
  try {
    const u = new URL(value);
    return u.protocol === 'https:' && !u.username && !u.password &&
      authHosts.has(u.hostname.toLowerCase());
  } catch { return false; }
};
const validId = value => typeof value === 'string' &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(value);

export class AkarnetBrowserBroker {
  #launch; #redeem; #confirm; #save; #now; #sessions = new Map();
  #activeOrganizations = new Set(); #max; #authHosts;
  #completed = new Map();
  #startingOrganizations = new Set();

  constructor({ browserLauncher, redeemGrant, confirmIdentity, saveVerifiedSession,
    now = () => Date.now(), maxSessions = 2, allowedAuthHosts = [] }) {
    if (![browserLauncher, redeemGrant, confirmIdentity, saveVerifiedSession]
      .every(fn => typeof fn === 'function')) throw new Error('missing_trusted_dependency');
    this.#launch = browserLauncher; this.#redeem = redeemGrant;
    this.#confirm = confirmIdentity; this.#save = saveVerifiedSession;
    if (!Array.isArray(allowedAuthHosts) || allowedAuthHosts.length > 6 ||
        !allowedAuthHosts.every(host => typeof host === 'string' &&
          /^[a-z0-9](?:[a-z0-9.-]{0,251}[a-z0-9])?$/.test(host) &&
          host.includes('.') && !host.includes('..')))
      throw new Error('invalid_auth_host_configuration');
    this.#authHosts = new Set(allowedAuthHosts);
    this.#now = now; this.#max = maxSessions;
  }

  async start({ organizationId, userId, grantId, grantToken, device = 'desktop', width, height }) {
    if (!validId(organizationId) || !validId(userId)) throw new Error('invalid_scope');
    if (device !== 'desktop' && device !== 'mobile') throw new Error('invalid_viewport');
    if (this.#startingOrganizations.has(organizationId))
      throw new Error('broker_busy');
    const existing = [...this.#sessions.entries()].find(([, s]) => s.organizationId === organizationId);
    // A fresh authorized start by the same operator can replace an abandoned
    // login window. Never take over a different user's active session.
    if (existing && (existing[1].userId !== userId || existing[1].waiting > 0))
      throw new Error('broker_busy');
    if (!existing && (this.#activeOrganizations.has(organizationId) ||
        this.#activeOrganizations.size >= this.#max))
      throw new Error('broker_busy');
    this.#startingOrganizations.add(organizationId);
    this.#activeOrganizations.add(organizationId);
    let browser;
    let ownsReservation = !existing;
    try {
      // MUST be atomic and persistent; an in-memory grant store is not sufficient.
      if (await this.#redeem({ organizationId, userId, grantId, grantToken }) !== true)
        throw new Error('grant_not_authorized');
      if (existing) {
        const [oldId, old] = existing;
        if (old.waiting > 0) throw new Error('broker_busy');
        if (this.#sessions.get(oldId) === old) {
          // close() removes the old session synchronously before awaiting Chromium.
          const closing = this.close({ sessionId: oldId, organizationId, userId });
          this.#activeOrganizations.add(organizationId);
          ownsReservation = true;
          await closing;
        } else {
          this.#activeOrganizations.add(organizationId);
          ownsReservation = true;
        }
      }
      browser = await this.#launch();
      const defaults = device === 'mobile'
        ? { width: 390, height: 844 } : { width: 1280, height: 720 };
      const viewport = {
        width: Number.isInteger(width) ? Math.max(320, Math.min(1280, width)) : defaults.width,
        height: Number.isInteger(height) ? Math.max(320, Math.min(844, height)) : defaults.height
      };
      const context = await browser.newContext({
        acceptDownloads: false, viewport, isMobile: device === 'mobile',
        hasTouch: device === 'mobile', deviceScaleFactor: 2
      });
      // Conservative allowlist: external identity-provider redirects remain blocked
      // until their trust and login flow have been explicitly reviewed.
      await context.route('**/*', route => isAllowedLoginUrl(
        route.request().url(), this.#authHosts)
        ? route.continue() : route.abort());
      const page = await context.newPage();
      page.on('popup', popup => { void popup.close().catch(() => {}); });
      await page.goto('https://akarnet.se/', { waitUntil: 'domcontentloaded', timeout: 30000 });
      if (!isAkarnet(page.url())) throw new Error('navigation_blocked');
      const sessionId = randomBytes(32).toString('base64url');
      const sweepTimer = setInterval(() => {
        const s = this.#sessions.get(sessionId);
        if (s && (this.#now() >= s.expiresAt ||
          this.#now() - s.lastAction >= 2 * 60_000)) {
          void this.close({ sessionId, organizationId, userId });
        }
      }, 15_000);
      sweepTimer.unref?.();
      this.#sessions.set(sessionId, { browser, context, page, organizationId, userId,
        expiresAt: this.#now() + 10 * 60_000, lastAction: this.#now(),
        sweepTimer, queue: Promise.resolve(), waiting: 0, viewport, device });
      return sessionId;
    } catch (error) {
      await browser?.close().catch(() => {});
      if (ownsReservation) this.#activeOrganizations.delete(organizationId);
      throw error;
    } finally {
      this.#startingOrganizations.delete(organizationId);
    }
  }

  async #withSession(scope, action, markActivity = true) {
    const s = this.#sessions.get(scope.sessionId);
    if (!s || s.organizationId !== scope.organizationId || s.userId !== scope.userId)
      throw new Error('session_not_found');
    if (this.#now() >= s.expiresAt || this.#now() - s.lastAction >= 2 * 60_000)
      throw new Error('session_expired');
    if (s.waiting >= 6) throw new Error('session_busy');
    s.waiting++;
    const previous = s.queue;
    let release;
    s.queue = new Promise(resolve => { release = resolve; });
    await previous;
    try {
      if (!this.#sessions.has(scope.sessionId)) throw new Error('session_not_found');
      if (this.#now() >= s.expiresAt || this.#now() - s.lastAction >= 2 * 60_000)
        throw new Error('session_expired');
      if (!isAllowedLoginUrl(s.page.url(), this.#authHosts))
        throw new Error('login_redirect_not_allowed');
      const result = await action(s);
      if (!isAllowedLoginUrl(s.page.url(), this.#authHosts))
        throw new Error('login_redirect_not_allowed');
      if (markActivity) s.lastAction = this.#now();
      return result;
    } finally { s.waiting--; release(); }
  }

  // Buffer contains sensitive content: never cache, log or send to unauthenticated users.
  async screenshot(scope) {
    return this.#withSession(scope, s =>
      s.page.screenshot({ type: 'png', scale: 'device', timeout: 10000 }), false);
  }
  async click(scope, { x, y }) {
    if (!Number.isInteger(x) || !Number.isInteger(y) ||
        x < 0 || y < 0 || x >= 1280 || y >= 844)
      throw new Error('invalid_input');
    await this.#withSession(scope, s => {
      if (x >= s.viewport.width || y >= s.viewport.height)
        throw new Error('invalid_input');
      return s.device === 'mobile'
        ? s.page.touchscreen.tap(x, y) : s.page.mouse.click(x, y);
    });
  }
  async scroll(scope, deltaY) {
    if (!Number.isInteger(deltaY) || Math.abs(deltaY) > 1100)
      throw new Error('invalid_input');
    await this.#withSession(scope, s => s.page.mouse.wheel(0, deltaY));
  }
  async type(scope, text) {
    if (typeof text !== 'string' || text.length > 256 ||
        /[\u0000-\u0008\u000b\u000c\u000e-\u001f]/.test(text))
      throw new Error('invalid_input');
    // May include passwords; never log, echo or persist typed characters.
    // For printable ASCII, emit real keydown/keypress/keyup events. Some
    // external login forms listen for these and do not react to insertText(),
    // which dispatches only the input event. Preserve insertText for Unicode.
    await this.#withSession(scope, s => /^[ -~]*$/.test(text)
      ? s.page.keyboard.type(text)
      : s.page.keyboard.insertText(text));
  }
  async key(scope, key) {
    if (!new Set(['Tab', 'Enter', 'Backspace', 'Delete', 'Escape', 'ArrowUp',
      'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Space']).has(key))
      throw new Error('invalid_input');
    await this.#withSession(scope, s => s.page.keyboard.press(key));
  }

  #hasReceipt(scope) {
    const receipt = this.#completed.get(scope.sessionId);
    return !!receipt && receipt.expiresAt > this.#now() &&
      receipt.organizationId === scope.organizationId && receipt.userId === scope.userId;
  }

  async finish(scope) {
    // A short-lived scoped receipt makes success recoverable if the HTTP response is lost.
    if (this.#hasReceipt(scope)) return { status: 'connected' };
    let result;
    try {
      result = await this.#withSession(scope, async s => {
        if (this.#hasReceipt(scope)) return { status: 'connected' };
        // External IdP text is NEVER evidence of an authenticated Åkarnet session.
        // Require completed return navigation to the genuine Åkarnet origin.
        if (!isAkarnet(s.page.url())) return { status: 'login_required' };
        // Only server-observed authenticated Åkarnet header counts as identity.
        let body;
        try { body = await s.page.locator('body').innerText({ timeout: 1000 }); }
        catch { return { status: 'login_required' }; }
        if (!isAkarnet(s.page.url())) return { status: 'login_required' };
        const email = extractAuthenticatedEmail(body);
        if (!email) return { status: 'login_required' };
        if (await this.#confirm({ organizationId: s.organizationId, userId: s.userId,
          authenticatedEmail: email }) !== true)
          throw new Error('identity_mismatch');
        const storageState = filterAkarnetSession(await s.context.storageState());
        // A trusted vault must encrypt before persisting. Never return raw state.
        await this.#save({ organizationId: s.organizationId, userId: s.userId, storageState });
        for (const [id, receipt] of this.#completed)
          if (receipt.expiresAt <= this.#now()) this.#completed.delete(id);
        if (this.#completed.size >= 256) this.#completed.delete(this.#completed.keys().next().value);
        this.#completed.set(scope.sessionId, { organizationId: scope.organizationId,
          userId: scope.userId, expiresAt: this.#now() + 60_000 });
        return { status: 'connected' };
      }, false);
    } catch (error) {
      if (this.#hasReceipt(scope)) return { status: 'connected' };
      if (!['session_busy', 'session_not_found', 'session_expired'].includes(error?.message))
        await this.close(scope);
      throw error;
    }
    if (result.status === 'connected') await this.close(scope);
    return result;
  }

  async close({ sessionId, organizationId, userId }) {
    const s = this.#sessions.get(sessionId);
    if (!s || s.organizationId !== organizationId || s.userId !== userId) return false;
    this.#sessions.delete(sessionId);
    clearInterval(s.sweepTimer);
    this.#activeOrganizations.delete(organizationId);
    await s.browser.close().catch(() => {});
    return true;
  }
  async closeAll() {
    await Promise.all([...this.#sessions].map(([sessionId, s]) =>
      this.close({ sessionId, organizationId: s.organizationId, userId: s.userId })));
  }
}
