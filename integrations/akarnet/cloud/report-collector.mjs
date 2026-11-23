// Isolated staging collector: uses encrypted session created by the interactive
// browser broker. Never opens a login dialog or imports a user's browser profile.
import { extractAuthenticatedEmail } from '../identity.mjs';
import { boundsForMonth, previousClosedMonth, exportMonth } from '../monthly-flow.mjs';
import { filterAkarnetSession } from './session-identity.mjs';

const uuid = x => typeof x === 'string' &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(x);
const MAX_BYTES = 50 * 1024 * 1024;
const allowedExt = name => typeof name === 'string' && /\.xlsx?$/i.test(name)
  ? (name.toLowerCase().endsWith('.xlsx') ? '.xlsx' : '.xls') : null;
export function createAkarnetCloudCollector({
  sessionVault, reportVault, verifyIdentity, updateRun, browserLauncher = async () => {
    const {chromium}=await import('playwright');
    return chromium.launch({headless:true,args:['--no-sandbox']});
  }
}) {
  const active = new Set();
  const collect = async ({organizationId,userId,runId,period}) => {
    if (![organizationId,userId,runId].every(uuid) ||
        !/^20\d{2}-(0[1-9]|1[0-2])$/.test(period))
      throw new Error('invalid_input');
    const bounds=boundsForMonth(period), latest=previousClosedMonth();
    const age=Number(latest.period.slice(0,4))*12+Number(latest.period.slice(5,7))-
      Number(period.slice(0,4))*12-Number(period.slice(5,7));
    if(!bounds || age<0 || age>35) throw new Error('invalid_period');
    if(active.has(organizationId)) throw new Error('sync_already_running');
    active.add(organizationId);
    let browser, timer;
    const safeEvent = async (status, details = {}) =>
      updateRun({organizationId,userId,runId,status,...details});
    try {
      const saved=await sessionVault.load(organizationId);
      if(!saved) throw new Error('session_expired');
      browser=await browserLauncher();
      timer=setTimeout(()=>{void browser?.close().catch(()=>{});},4*60_000);
      timer.unref?.();
      const context=await browser.newContext({
        acceptDownloads:true,storageState:saved,viewport:{width:1280,height:720}
      });
      await context.route('**/*',route=>{
        try {
          const url=new URL(route.request().url());
          if(url.protocol==='https:' &&
              (url.hostname==='akarnet.se'||url.hostname.endsWith('.akarnet.se')))
            return route.continue();
        } catch { /* fail closed */ }
        return route.abort();
      });
      const page=await context.newPage();
      await page.goto('https://akarnet.se/',{waitUntil:'domcontentloaded',timeout:30000});
      const authenticatedEmail=async()=>{
        if(!page.url().startsWith('https://akarnet.se/')) return null;
        // The authenticated header is rendered after DOMContentLoaded in
        // Åkarnet. Match the timing used by the proven local bridge.
        try {
          await page.waitForFunction(() =>
            /Inloggad\\s+som\\s*:\\s*[A-Z0-9._%+-]+@[A-Z0-9.-]+\\.[A-Z]{2,}/i
              .test(document.body?.innerText ?? ''), null, {timeout:8000});
        } catch { return null; }
        return extractAuthenticatedEmail(
          await page.locator('body').innerText({timeout:10000}));
      };
      const email=await authenticatedEmail();
      if(!email || await verifyIdentity({organizationId,userId,runId,email}) !== true)
        throw new Error('session_expired_or_account_mismatch');
      if(await safeEvent('fetching')!==true) throw new Error('run_not_authorized');
      // This function already enforces exact historical period and verifies
      // "Inga träffar", filters and original XLS export on empty months.
      const download=await exportMonth(page,bounds,()=>{});
      if(!download) throw new Error('missing_report_file');
      const ext=allowedExt(download.suggestedFilename());
      if(!ext) throw new Error('invalid_artifact_format');
      const stream=await download.createReadStream();
      const chunks=[];
      let size=0;
      for await (const chunk of stream) {
        size+=chunk.length;
        if(size>MAX_BYTES) throw new Error('invalid_artifact_size');
        chunks.push(chunk);
      }
      if(size===0) throw new Error('invalid_artifact_size');
      const emailAfter=await authenticatedEmail();
      if(emailAfter!==email || await verifyIdentity({
        organizationId,userId,runId,email:emailAfter
      })!==true) throw new Error('account_mismatch');
      const bytes=Buffer.concat(chunks);
      try {
        const record=await reportVault.save(organizationId,runId,bytes,ext);
        if(await safeEvent('downloaded',{sha256:record.sha256,
          byteLength:record.bytes,extension:record.extension})!==true)
          throw new Error('report_registration_failed');
      } finally { bytes.fill(0); }
      // Keep the encrypted session fresh if Åkarnet rotated its cookies.
      await sessionVault.save(organizationId,filterAkarnetSession(await context.storageState()));
    } catch(error) {
      const permitted=new Set(['invalid_input','invalid_period','session_expired',
        'session_expired_or_account_mismatch','account_mismatch','missing_report_file',
        'interval_controls_not_verified','previous_month_control_failed',
        'search_filters_not_cleared','empty_search_no_response',
        'empty_search_not_visible','empty_search_wrong_period',
        'empty_search_filters_not_verified','invalid_artifact_format','invalid_artifact_size',
        'report_registration_failed','run_not_authorized']);
      // Only fixed codes travel to the trusted API. Never log Playwright errors.
      await safeEvent('failed',{code:permitted.has(error?.message)?
        error.message:'export_failed'}).catch(()=>{});
    } finally {
      clearTimeout(timer);
      await browser?.close().catch(()=>{});
      active.delete(organizationId);
    }
  };
  return { collect };
}
