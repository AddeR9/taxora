export interface InstallPrompt extends Event {
  prompt(): Promise<void>;
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}
let pending: InstallPrompt | null = null;
let installed = false;
const listeners = new Set<() => void>();
const notify = () => listeners.forEach(fn => fn());
window.addEventListener('beforeinstallprompt', event => {
  event.preventDefault();
  pending = event as InstallPrompt;
  notify();
});
window.addEventListener('appinstalled', () => {
  installed = true;
  pending = null;
  notify();
});
const mode = window.matchMedia('(display-mode: standalone)');
mode.addEventListener('change', notify);
export const isInstalled = () => installed || mode.matches ||
  (navigator as Navigator & { standalone?: boolean }).standalone === true;
export const subscribeInstall = (fn: () => void) => {
  listeners.add(fn);
  return () => { listeners.delete(fn); };
};
export async function requestInstall() {
  const event = pending;
  if (!event) return 'unavailable';
  pending = null;
  try {
    await event.prompt();
    const choice = await event.userChoice;
    if (choice.outcome === 'accepted') installed = true;
    return choice.outcome;
  } catch { return 'unavailable'; }
  finally { notify(); }
}
