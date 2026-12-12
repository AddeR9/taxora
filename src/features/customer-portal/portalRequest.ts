// Each portal request owns its deadline; optional account information must not block reports.
export async function portalRequest<T>(request: (signal: AbortSignal) => Promise<T>, parent?: AbortSignal, timeoutMs = 12000): Promise<T> {
  const controller = new AbortController();
  const cancel = () => controller.abort();
  if (parent?.aborted) throw new Error('Request cancelled');
  parent?.addEventListener('abort', cancel, { once: true });
  const timer = setTimeout(cancel, timeoutMs);
  let onAbort: (() => void) | undefined;
  try {
    const aborted = new Promise<never>((_, reject) => {
      onAbort = () => reject(new Error('Request cancelled or timed out'));
      controller.signal.addEventListener('abort', onAbort, { once: true });
    });
    return await Promise.race([Promise.resolve().then(() => request(controller.signal)), aborted]);
  } finally {
    clearTimeout(timer);
    parent?.removeEventListener('abort', cancel);
    if(onAbort) controller.signal.removeEventListener('abort', onAbort);
  }
}
