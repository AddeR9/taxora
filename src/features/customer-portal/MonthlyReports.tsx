import { useEffect, useMemo, useRef, useState } from 'react';
import { portalRequest } from '@/features/customer-portal/portalRequest';
import { BankWorkspace } from '@/features/bank/BankWorkspace';
import {bankApi} from '@/features/bank/bankApi';
import {BankReconciliationSummary} from '@/features/bank/BankReconciliationSummary';
import type {BankCostMonth} from '@/features/bank/bankApi';
import {BankUpload,inspectBankUpload} from '@/features/bank/BankUpload';
import type {PendingBankUpload} from '@/features/bank/BankUpload';
import { IncomeStatementCard, readIncome } from '@/features/documents/IncomeStatementCard';
import { IncomeSourceIcon } from '@/shared/ui/IncomeSourceIcon';
import { ReportActionsMenu } from '@/shared/ui/ReportActionsMenu';
import { MonthlyPaymentConfirmation } from '@/features/documents/MonthlyPaymentConfirmation';
import { ExpenseDecisionSummary } from './ExpenseDecisionSummary';
import { TaxiIncomeStatus } from './TaxiIncomeStatus';
import { currentMonthlyCost, formatDocumentAmount } from '@/features/documents/costSummary';
import type { MonthlyCostSnapshot } from '@/features/documents/costSummary';
import { DocumentUpload, MonthlyDocuments, isIncomeDocument } from '@/features/documents/AccountingDocuments';
import type { UploadProgress } from '@/features/documents/uploadFeedback';
import { bankIntake } from '@/features/bank/bankIntakeApi';
import type { BankIntakeItem } from '@/features/bank/bankIntakeApi';
import { BankRequestError } from '@/features/bank/bankApi';
import type { DraftDocument } from '@/features/documents/AccountingDocuments';
import { listDocuments, listMonthlyCostSummaries, uploadDocument, saveDocument, correctDocumentCategory, repairVehicleTaxNotice, excludeDocument, restoreDocument, retryIncomeDocument, DocumentRequestError, saveInvoiceAllocation, confirmLoan, confirmLease } from '@/features/documents/accountingDocumentsApi';
import type { LineAllocation } from '@/features/documents/accountingDocumentsApi';
import '@/features/documents/accountingDocuments.css';
import { getReportDetails, reportDownloadUrl } from '@/features/connections/connectionApi';
import { SalesApprovalCard } from '@/features/customer-portal/SalesApprovalCard';
import type { ReportDetails } from '@/features/connections/connectionApi';
import type { Report } from '@/features/connections/connectionApi';

type Status = { label: string; tone: 'success' | 'warning' | 'error' | 'neutral' | 'info'; completed: boolean; empty: boolean };

const monthFormatter = new Intl.DateTimeFormat('sv-SE', { month: 'long', year: 'numeric', timeZone: 'UTC' });

export function reportStatus(status?: string): Status {
  switch (status?.toLowerCase()) {
    case 'completed_empty':
    case 'no_activity':
      return { label: 'Klart', tone: 'success', completed: true, empty: true };
    case 'completed':
    case 'verified':
      return { label: 'Klart', tone: 'success', completed: true, empty: false };
    case 'queued':
      return { label: 'Saknas', tone: 'warning', completed: false, empty: false };
    case 'awaiting_login':
    case 'reauth_required':
      return { label: 'Saknas', tone: 'warning', completed: false, empty: false };
    case 'failed':
    case 'error':
      return { label: 'Misslyckad', tone: 'error', completed: false, empty: false };
    case 'fetching':
      return { label: 'Under kontroll', tone: 'warning', completed: false, empty: false };
    case 'validating':
    case 'pending_review':
    case 'downloaded':
    case 'processing':
      return { label: 'Under kontroll', tone: 'warning', completed: false, empty: false };
    default:
      return { label: status ? 'Status okänd' : 'Saknas', tone: 'neutral', completed: false, empty: false };
  }
}

function reportMonth(period: string): string | null {
  const match = /^(\d{4})-(0[1-9]|1[0-2])(?:-\d{2})?$/.exec(period);
  return match ? `${match[1]}-${match[2]}` : null;
}

function MonthIcon({ name }: { name: 'download' | 'eye' | 'check' | 'clock' | 'alert' }) {
  const paths: Record<typeof name, React.ReactNode> = {
    download: <><path d="M12 3v12m-4-4 4 4 4-4M4 17v4h16v-4" /></>,
    eye: <><path d="M2 12s3.6-6 10-6 10 6 10 6-3.6 6-10 6S2 12 2 12Z" /><circle cx="12" cy="12" r="2.5" /></>,
    check: <path d="m5 12 4 4L19 6" />,
    clock: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
    alert: <><circle cx="12" cy="12" r="9" /><path d="M12 7v6m0 4h.01" /></>,
  };
  return <svg width="17" height="17" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">{paths[name]}</svg>;
}

export function StatusChip({ status }: { status: Status }) {
  return <span className={`taxora-chip taxora-chip-${status.tone}`}>
    <MonthIcon name={status.tone === 'success' ? 'check' : (status.tone === 'error' || status.tone === 'warning') ? 'alert' : 'clock'} />
    {status.label}
  </span>;
}

export function MonthlyReports({ reports, reportsLoading, reportsFailed, onRetryReports, onReportsChanged, uploadRequest = 0 }: {
  reports: Report[];
  reportsLoading: boolean;
  reportsFailed: boolean;
  onRetryReports: () => void;
  onReportsChanged: () => Promise<void>;
  uploadRequest?: number;
}) {
  // Month boundaries follow Sweden, not the browser's current time zone.
  const currentParts = new Intl.DateTimeFormat('en-GB', {
    year: 'numeric', month: 'numeric', timeZone: 'Europe/Stockholm'
  }).formatToParts(new Date());
  const currentYear = Number(currentParts.find(p => p.type === 'year')?.value);
  const currentMonth = Number(currentParts.find(p => p.type === 'month')?.value);
  // Two complete calendar years back, PLUS the current year.
  // In November 2026 this means Jan 2024 through Oct 2026.
  const availableYears = [currentYear, currentYear - 1, currentYear - 2];
  const [year, setYear] = useState(currentYear);
  const [showAll, setShowAll] = useState(false);
  const [expanded, setExpanded] = useState<string[]>([]);
  const [expandedReports, setExpandedReports] = useState<string[]>([]);
  const [documents, setDocuments] = useState<DraftDocument[]>([]);
  const [uploadNotice, setUploadNotice] = useState("");
  const [uploadProgress,setUploadProgress] = useState<UploadProgress|null>(null);
  const [removedDocument,setRemovedDocument]=useState<{id:string;revision:string;name:string}|null>(null);
  const [documentActionNotice,setDocumentActionNotice]=useState("");
  const documentMonths = availableYears.flatMap(y => Array.from({ length: y === currentYear ? currentMonth : 12 }, (_, i) => `${y}-${String((y === currentYear ? currentMonth : 12) - i).padStart(2, '0')}`));
  const [busy, setBusy] = useState(false);
  const [documentsReady,setDocumentsReady]=useState(false);
  const [documentsLoading,setDocumentsLoading]=useState(true);
  const [documentsFailed,setDocumentsFailed]=useState(false);
  const [documentReadAttempt,setDocumentReadAttempt]=useState(0);
  const [error, setError] = useState('');
  const [costSnapshots,setCostSnapshots]=useState<{year:number;source:DraftDocument[];rows:MonthlyCostSnapshot[]}|null>(null);
  const [costSnapshotError,setCostSnapshotError]=useState('');
  useEffect(()=>{
    if(busy||!documentsReady)return;
    let active=true;
    setCostSnapshotError('');
    listMonthlyCostSummaries(year).then(rows=>{
      if(active)setCostSnapshots({year,source:documents,rows});
    }).catch(()=>{
      if(active){setCostSnapshots(null);setCostSnapshotError('Kostnadssummorna kunde inte hämtas. Uppdatera underlagen för att försöka igen.');}
    });
    return ()=>{active=false;};
  },[year,documents,busy,documentsReady]);
  const [pendingBanks,setPendingBanks]=useState<PendingBankUpload[]>([]);
  const [bankRevision,setBankRevision]=useState(0);
  const [intakePending,setIntakePending]=useState(0);
  const [intakeItems,setIntakeItems]=useState<BankIntakeItem[]>([]);
  const intakeResolved=useRef<number|null>(null);
  const intakeEnabled=useRef<boolean|null>(null);
  const [intakeRefresh,setIntakeRefresh]=useState(0);
  const [paymentRefresh,setPaymentRefresh]=useState(0);
  const paymentChanged=()=>{setPaymentRefresh(n=>n+1);setBankRevision(n=>n+1);};
  const [bankMonths,setBankMonths]=useState<BankCostMonth[]>([]);
  const [bankError,setBankError]=useState('');
  useEffect(()=>{
    let active=true;
    bankApi.costMonths().then(result=>{if(active){setBankMonths(result);setBankError('');}}).catch(()=>{if(active){setBankMonths([]);setBankError('Bankkostnaderna kunde inte hämtas. Ladda om sidan.');}});
    return ()=>{active=false;};
  },[bankRevision,documents]);
  const locked = useRef(false);
  const revision = useRef(0);
  useEffect(()=>{
    let active=true;let running=false;
    const refresh=async()=>{
      if(running||locked.current||document.visibilityState==='hidden')return;
      running=true;const generation=revision.current;
      try{
        const status=await bankIntake.status();
        if(!active||locked.current||generation!==revision.current)return;
        intakeEnabled.current=status.enabled;
        setIntakePending(status.pending);setIntakeItems(status.items.filter(x=>!x.resolvedAt));
        if(intakeResolved.current!==null&&status.resolved!==intakeResolved.current)setBankRevision(n=>n+1);
        intakeResolved.current=status.resolved;
      }catch{/* an unavailable read never asserts receipt */}
      finally{running=false;}
    };
    void refresh();const timer=window.setInterval(refresh,15000);
    window.addEventListener('focus',refresh);
    return()=>{active=false;window.clearInterval(timer);window.removeEventListener('focus',refresh);};
  },[intakeRefresh,busy]);
  // Loading existing documents is a read, not an upload lock. A stale response
  // must never replace a newly uploaded document.
  useEffect(() => {
    const controller = new AbortController();
    const generation = revision.current;
    const current=()=>!controller.signal.aborted && generation===revision.current && !locked.current;
    setDocumentsLoading(true);setDocumentsFailed(false);
    portalRequest(listDocuments,controller.signal)
      .then(rows=>{if(current()){setDocuments(rows);setDocumentsReady(true);}})
      .catch(()=>{if(current()){setDocumentsFailed(true);setDocumentsReady(false);}})
      .finally(()=>{if(current())setDocumentsLoading(false);});
    return ()=>controller.abort();
  },[documentReadAttempt]);
  const perform = async (action: () => Promise<void>) => {
    if (locked.current) return;
    locked.current = true; revision.current++; setBusy(true); setError('');
    try { await action(); }
    catch (e) { setError(e instanceof Error ? e.message : 'Dokumentåtgärden misslyckades.'); }
    finally {
      locked.current = false; setBusy(false);
      // A write invalidates an in-flight initial/list refresh; fetch a new snapshot.
      if(documentsLoading||!documentsReady)setDocumentReadAttempt(n=>n+1);
    }
  };
  const pendingAnalysis = documents.some(d => d.analysisState === 'queued' || d.analysisState === 'processing' || d.adminReviewPending);
  useEffect(() => {
    if (!pendingAnalysis || !documentsReady || documentsLoading) return;
    let active = true; let running = false;
    const timer = window.setInterval(async () => {
      if (locked.current || running) return;
      running = true; const generation = revision.current;
      try {
        const rows = await portalRequest(listDocuments);
        if (active && !locked.current && generation === revision.current) setDocuments(rows);
      } catch { /* keep pending UI; explicit refresh remains available */ }
      finally { running = false; }
    }, 4000);
    return () => { active = false; window.clearInterval(timer); };
  }, [pendingAnalysis,documentsReady,documentsLoading]);
  // The monthly list owns the persisted allocation so both summaries update in the same render.
  const allocateDocument = async (id: string, documentRevision: string, choices: LineAllocation[]) => {
    if (locked.current) throw new Error('En annan dokumentåtgärd pågår.');
    locked.current = true; revision.current++; setBusy(true); setError('');
    try {
      const result = await saveInvoiceAllocation(id, documentRevision, choices);
      setDocuments(old => old.map(d => d.id === id && d.invoiceAllocation
        ? { ...d, revision: result.revision, costAssessment: result.costAssessment ?? null, portalAssessment: result.portalAssessment ?? null, invoiceAllocation: { ...d.invoiceAllocation, allocation: result.allocation } }
        : d));
      return result;
    } finally { locked.current = false; setBusy(false); if(documentsLoading||!documentsReady)setDocumentReadAttempt(n=>n+1); }
  };
  const confirmLoanDocument = async (id:string,documentRevision:string,registerLoan=false,registerVehicle=false,existingLoanId?:string,existingLoanRevision?:string)=>{
    if(locked.current)throw new Error('En annan dokumentåtgärd pågår.');
    locked.current=true;revision.current++;setBusy(true);setError('');
    try{
      const result=await confirmLoan(id,documentRevision,registerLoan,registerVehicle,existingLoanId,existingLoanRevision);
      setDocuments(old=>old.map(d=>d.id===id?{...d,revision:result.revision,costAssessment:result.costAssessment??null,portalAssessment:result.portalAssessment??null,financing:result.financing}:d));
      return result;
    }finally{locked.current=false;setBusy(false);if(documentsLoading||!documentsReady)setDocumentReadAttempt(n=>n+1);}
  };
  const confirmLeaseDocument=async(id:string,documentRevision:string)=>{
    if(locked.current)throw new Error('En annan dokumentåtgärd pågår.');
    locked.current=true;revision.current++;setBusy(true);setError('');
    try{
      const result=await confirmLease(id,documentRevision);
      setDocuments(old=>old.map(d=>d.id===id?{...d,revision:result.revision,costAssessment:result.costAssessment??null,portalAssessment:result.portalAssessment??null,lease:result.lease}:d));
      return result;
    }finally{locked.current=false;setBusy(false);if(documentsLoading||!documentsReady)setDocumentReadAttempt(n=>n+1);}
  };
  const reloadDocuments = () => { if(!locked.current){setError('');setDocumentsLoading(true);setDocumentsFailed(false);setDocumentReadAttempt(n=>n+1);} };
  const addDocuments = (files: File[]) => { void perform(async () => {
    setUploadNotice("");
    setUploadProgress({completed:0,total:files.length});
    try {
    let completed=0;
    const failed: string[] = [];
    let saved = 0;
    let duplicates = 0;
    const reportMonthKeys = new Set<string>();
    let importedMonths = 0;
    let importedBanks=0;
    let intakeReceived=0;
    if(intakeEnabled.current===null){try{intakeEnabled.current=(await bankIntake.status()).enabled;}catch{/* preserve existing path until capability is known */}}
    const receiveForReview=async(file:File)=>{
      if(intakeEnabled.current!==true){failed.push(file.name+': Underlaget kunde inte tolkas. Kontakta support.');return;}
      try{const result=await bankIntake.receive(file);if(result.alreadyPresent||result.duplicate)duplicates++;else if(result.imported)importedBanks++;else {intakeReceived++;setIntakePending(n=>n+1);}}
      catch(e){failed.push(file.name+': '+(e instanceof Error?e.message:'Underlaget kunde inte sparas.'));}
    };
    const queueBank=async(file:File)=>{
      try{const result=await inspectBankUpload(file);if('file' in result)setPendingBanks(old=>[...old,result]);else if(result.alreadyImported)duplicates++;else importedBanks++;}
      catch(e){
        if(e instanceof BankRequestError&&['unsupported_bank_format','invalid_workbook','invalid_bank_row','invalid_bank_order','bank_balance_mismatch','invalid_bank_period','invalid_date','overlapping_period_review','bank_account_mismatch'].includes(e.code))
          await receiveForReview(file);
        else failed.push(file.name+': '+(e instanceof Error?e.message:'Kontoutdraget kunde inte läsas.'));
      }
    };
    for (const file of files) {
      try {
      if(/\.csv$/i.test(file.name)){if(intakeEnabled.current===true)await receiveForReview(file);else await queueBank(file);continue;}
      try {
        const result = await uploadDocument(file);
        if (result.reportImported) {
          for (const period of result.periods ?? [result.period]) reportMonthKeys.add(period.slice(0,7));
          if (result.alreadyPresent) duplicates++;
          else importedMonths += result.importedCount ?? 1;
        } else { setDocuments(old => [result.document, ...old]); saved++; if (isIncomeDocument(result.document) && result.document.month) reportMonthKeys.add(result.document.month); }
      }
      catch (e) {
        if (e instanceof DocumentRequestError && e.code === 'bank_statement') await queueBank(file);
        else if(e instanceof DocumentRequestError && e.code==='unsupported_report_format') await receiveForReview(file);
        else if (e instanceof DocumentRequestError && e.code === 'duplicate_document') duplicates++;
        else failed.push(file.name + ': ' + (e instanceof Error ? e.message : 'Det gick inte att spara filen.'));
      }
      } finally { completed++; setUploadProgress({completed,total:files.length}); }
    }
    if(importedBanks||duplicates)setBankRevision(n=>n+1);
    if (saved || duplicates || importedMonths || importedBanks || intakeReceived) setUploadNotice([
      intakeReceived ? `${intakeReceived} underlag mottagna för kontroll.` : '',
      importedBanks ? `${importedBanks} kontoutdrag importerade.` : '',
      importedMonths ? (importedMonths === 1 ? 'Åkarnet: 1 månad importerad.' : `Åkarnet: ${importedMonths} månader importerade.`) : '',
      saved ? (saved === 1 ? '1 underlag sparat.' : saved + ' underlag sparade.') : '',
      duplicates ? (duplicates === 1 ? 'Ett underlag finns redan.' : duplicates + ' underlag finns redan.') + ' Ingen dubblett skapades.' : ''
    ].filter(Boolean).join(' '));
    if (reportMonthKeys.size) {
      const keys = [...reportMonthKeys].sort();
      const key = keys[keys.length - 1];
      try {
        await onReportsChanged();
        setYear(Number(key.slice(0,4))); setShowAll(true);
        setExpanded(old => [...new Set([...old, ...keys])]);
      } catch { failed.push('Rapporten sparades men översikten kunde inte uppdateras. Ladda om sidan.'); }
    }
    if (duplicates || reportMonthKeys.size) {
      try { setDocuments(await portalRequest(listDocuments)); }
      catch { failed.push('Listan kunde inte uppdateras. Försök igen.'); }
    }
    if (failed.length) setError(failed.join(' · '));
    } finally {setUploadProgress(null);setIntakeRefresh(n=>n+1);}
  }); };
  const updateDocument = (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => { void perform(async () => {
    const doc = documents.find(d => d.id === id);
    if (!doc) return;
    const next = { ...doc, ...changes, analysisState: 'manual', costAssessment:null, portalAssessment:null };
    await saveDocument(next); setDocuments(old => old.map(d => d.id === id ? next : d));
    setDocuments(await portalRequest(listDocuments));
  }); };
  const correctCategory=async(id:string,documentRevision:string,category:string|{localName:string|null})=>{
    if(locked.current)throw new Error('En annan ändring pågår.');
    locked.current=true;revision.current++;setBusy(true);setError('');
    try{
      const next=await correctDocumentCategory(id,documentRevision,category);
      setDocuments(old=>old.map(d=>d.id===id?next:d));
    }finally{
      locked.current=false;setBusy(false);
      if(documentsLoading||!documentsReady)setDocumentReadAttempt(n=>n+1);
    }
  };
  // Old preliminary classifications are retried automatically on opening the
  // portal. Each revision is attempted once per visit; the server verifies the
  // original and rejects manual/reviewed/linked records before changing metadata.
  const attemptedTaxRepairs=useRef(new Set<string>());
  useEffect(()=>{
    if(!documentsReady||documentsLoading||busy||locked.current||attemptedTaxRepairs.current.size>=20)return;
    const doc=documents.find(d=>d.kind==='other'&&d.status==='needs_review'&&d.analysisState==='sorted'&&
      !!d.revision&&d.supplier?.trim().toLowerCase()==='transportstyrelsen'&&
      !attemptedTaxRepairs.current.has(d.id+':'+d.revision));
    if(!doc||!doc.revision)return;
    attemptedTaxRepairs.current.add(doc.id+':'+doc.revision);
    void perform(async()=>{
      try{
        const next=await repairVehicleTaxNotice(doc.id,doc.revision!);
        setDocuments(old=>old.map(d=>d.id===doc.id&&d.revision===doc.revision?next:d));
        setBankRevision(n=>n+1);
      }catch{ /* Unsupported originals remain available for ordinary review. */ }
    });
  },[documents,documentsReady,documentsLoading,busy]);
  const retryDocument = (id: string) => { void perform(async () => {
    const next = await retryIncomeDocument(id);
    setDocuments(old => old.map(d => d.id === id ? next : d));
    if (next.month) { setYear(Number(next.month.slice(0,4))); setShowAll(true); setExpanded(old => old.includes(next.month) ? old : [...old,next.month]); }
  }); };
  const removeDocument = (id: string) => { void perform(async () => {
    const doc=documents.find(d=>d.id===id);
    const exclusionRevision=await excludeDocument(id);
    setDocuments(old=>old.filter(d=>d.id!==id));
    setRemovedDocument(exclusionRevision&&doc?{id,revision:exclusionRevision,name:doc.supplier||doc.fileName}:null);
    setDocumentActionNotice('Underlaget har tagits bort.');
  }); };
  const undoDocumentRemoval=()=>{ if(!removedDocument)return; void perform(async()=>{
    await restoreDocument(removedDocument.id,removedDocument.revision);
    setRemovedDocument(null);
    setDocumentActionNotice('Underlaget har återställts.');
    try { setDocuments(await portalRequest(listDocuments)); }
    catch { setDocumentsReady(false); setDocumentReadAttempt(n=>n+1); }
  }); };
  const [details, setDetails] = useState<Record<string, ReportDetails>>({});
  useEffect(() => {
    let cancelled = false;
    setDetails({});
    const files = reports.filter(r => r.source.toLowerCase() === 'akarnet');
    // Limit concurrent archive reads, including when old months are present.
    let next = 0;
    const read = async () => {
      while (!cancelled && next < files.length) {
        const r = files[next++];
        try {
          const value = await getReportDetails(r.id);
          if (!cancelled) setDetails(old => ({...old,[r.id]:value}));
        } catch { if (!cancelled) setDetails(old => ({...old,[r.id]:{status:'pending_review',summary:null,hasFile:false}})); }
      }
    };
    void Promise.all(Array.from({length:Math.min(3,files.length)},read));
    return () => { cancelled = true; };
  }, [reports]);
  const money = (value: number) => new Intl.NumberFormat('sv-SE', { maximumFractionDigits: 2, minimumFractionDigits: 0 }).format(value) + ' kr';

  const byMonth = useMemo(() => {
    const map = new Map<string, Report>();
    for (const report of reports) {
      if (report.source.toLowerCase() !== 'akarnet') continue;
      const month = reportMonth(report.period);
      if (month) map.set(month, report);
    }
    return map;
  }, [reports]);

  const rows = useMemo(() => {
    const lastMonth = year === currentYear ? currentMonth : year < currentYear ? 12 : 0;
    return Array.from({ length: lastMonth }, (_, i) => {
      const number = lastMonth - i;
      const date = new Date(Date.UTC(year, number - 1, 1));
      const key = `${year}-${String(number).padStart(2, '0')}`;
      const report = byMonth.get(key);
      const detail = report ? details[report.id] : undefined;
      const ongoing = year === currentYear && number === currentMonth;
      return {
        key,
        label: monthFormatter.format(date).replace(/^./, ch => ch.toUpperCase()),
        ongoing,
        status: reportStatus(detail?.status ?? (report ? 'validating' : undefined)),
        report,
      };
    });
  }, [year, currentMonth, currentYear, byMonth, details]);

  const changeYear = (next: number) => { setYear(next); setShowAll(false); setExpanded([]); setExpandedReports([]); };
  // Older years are fully visible by default so January is always reachable.
  const visibleRows = (showAll || year < currentYear) ? rows : rows.slice(0, 6);
  const position = availableYears.indexOf(year);

  return <div className="taxora-accounting-workspace">
    {documentActionNotice&&<div className="taxora-document-undo">
      <span role="status">{removedDocument?removedDocument.name+': ':''}{documentActionNotice}</span>
      {removedDocument&&<button type="button" className="taxora-bank-secondary" disabled={busy} onClick={undoDocumentRemoval}>Ångra</button>}
      <button type="button" className="taxora-doc-link" aria-label="Stäng meddelande" onClick={()=>{setRemovedDocument(null);setDocumentActionNotice('');}}>Stäng</button>
    </div>}
    <DocumentUpload documents={documents} onAdd={addDocuments} onUpdate={updateDocument} onRemove={removeDocument} onRetry={retryDocument} months={documentMonths} busy={busy} error={error} uploadNotice={uploadNotice} uploadProgress={uploadProgress} pendingBankCount={pendingBanks.length} intakePending={intakePending} onReload={reloadDocuments} uploadRequest={uploadRequest}/>
    {intakeItems.length>0&&<details className="taxora-doc-message"><summary>Underlag under kontroll</summary>
      {intakeItems.map(item=><div key={item.id} className="taxora-doc-review-row">
        <small>{item.extension.slice(1).toUpperCase()} · {new Date(item.createdAt).toLocaleString('sv-SE')}</small>
        <a href={'/api/bank-intake/'+encodeURIComponent(item.id)+'/original'} download>Visa original</a>
        <button type="button" className="taxora-doc-link taxora-doc-remove" disabled={busy} onClick={()=>void perform(async()=>{
          await bankIntake.withdraw(item.id,item.revision);
          setIntakeItems(old=>old.filter(x=>x.id!==item.id));setIntakePending(n=>Math.max(0,n-1));setUploadNotice('Underlaget är borttaget från granskningen.');setIntakeRefresh(n=>n+1);
        })}>Ta bort</button>
      </div>)}</details>}
    {documentsLoading&&<p role="status" className="taxora-cost-caption">Hämtar tidigare underlag … Du kan bifoga nya filer under tiden.</p>}
    {documentsFailed&&<div role="alert" className="portal-feedback portal-feedback-error"><p>Listan över tidigare underlag kunde inte hämtas. Du kan fortfarande bifoga nya filer.</p><button type="button" className="portal-minor-action" disabled={busy} onClick={reloadDocuments}>Försök igen</button></div>}
    {pendingBanks.length>0&&<BankUpload key={pendingBanks[0].id} item={pendingBanks[0]} disabled={busy} onCancel={()=>setPendingBanks(old=>old.slice(1))} onComplete={result=>{setPendingBanks(old=>old.slice(1));setBankRevision(n=>n+1);setUploadNotice(result.alreadyImported?"Kontoutdraget finns redan. Ingen dubblett skapades.":`Kontoutdrag sparat · ${result.rowCount} transaktioner.`);}}/>}
    {bankError&&<p role="alert">{bankError}</p>}
    {documentsReady&&<BankWorkspace documents={documents} months={bankMonths} refreshVersion={bankRevision} onChanged={()=>setBankRevision(n=>n+1)}/>}
    <section className="taxora-reports-card" aria-labelledby="taxora-monthly-title">
    <div className="taxora-reports-heading">
      <h2 id="taxora-monthly-title">Månadsöversikt</h2>
      <div className="taxora-year-picker" aria-label="Välj rapportår">
        <button type="button" aria-label="Föregående år" onClick={() => changeYear(availableYears[position + 1])}
          disabled={position === availableYears.length - 1} className="taxora-year-arrow">‹</button>
        <select value={year} aria-label="Rapportår" onChange={event => changeYear(Number(event.target.value))}>
          {availableYears.map(option => <option value={option} key={option}>{option}</option>)}
        </select>
        <button type="button" aria-label="Nästa år" onClick={() => changeYear(availableYears[position - 1])}
          disabled={position <= 0} className="taxora-year-arrow">›</button>
      </div>
    </div>
    {costSnapshotError&&<p role="alert" className="taxora-cost-caption">{costSnapshotError}</p>}
    {reportsLoading ? <p role="status" className="taxora-cost-caption">Hämtar månadsrapporter …</p> :
      reportsFailed ? <div role="alert" className="portal-feedback portal-feedback-error"><p>Månadsrapporterna kunde inte hämtas. Du kan fortfarande bifoga underlag.</p><button type="button" className="portal-minor-action" onClick={onRetryReports}>Försök igen</button></div> :
      !documentsReady ? <p className="taxora-cost-caption">{documentsFailed?'Månadsöversikten visas när underlagslistan har hämtats.':'Hämtar underlag till månadsöversikten …'}</p> : <>
    <div className="taxora-month-accordion">
      {visibleRows.length === 0 && <p className="taxora-doc-empty">Inga månader för det valda året ännu.</p>}
      {visibleRows.map(row => {
        const open = expanded.includes(row.key);
        const monthDocuments = documents.filter(doc => doc.month === row.key);
        const incomeDocuments = monthDocuments.filter(isIncomeDocument);
        const otherDocuments = monthDocuments.filter(doc => !isIncomeDocument(doc));
        const possibleOverlap = incomeDocuments.length > 1 || (incomeDocuments.length > 0 && !!row.report);
        const detail = row.report ? details[row.report.id] : undefined;
        const summary = detail?.summary;
        const incomeCount = incomeDocuments.length + (row.report ? 1 : 0);
        const bankMonth=bankMonths.find(m=>m.month===row.key);
        const hasDocuments = incomeCount + otherDocuments.length > 0 || !!bankMonth;
        const needsAction = monthDocuments.some(doc => (doc.analysisState === 'failed' && !doc.adminReviewPending) || doc.analysisState === 'manual_akarnet' || (isIncomeDocument(doc) && !readIncome(doc.incomeStatementJson))) || (!!row.report && (row.status.tone === 'error' || detail?.status === 'pending_review'));
        const processing = monthDocuments.some(doc => doc.analysisState === 'queued' || doc.analysisState === 'processing') || (!!row.report && !row.status.completed && (!detail || ['fetching','validating','downloaded','processing'].includes(detail.status)));
        const adminReview=monthDocuments.some(doc=>doc.adminReviewPending);
        const monthStatus: Status = { label: needsAction ? 'Behöver åtgärdas' : processing ? 'Bearbetas' : adminReview ? 'Kontrolleras' : hasDocuments ? 'Underlag finns' : 'Inga underlag', tone: needsAction ? 'warning' : processing||adminReview ? 'info' : hasDocuments ? 'success' : 'neutral', completed: false, empty: !hasDocuments };
        const reportOpen = expandedReports.includes(row.key);
        const singleStatement = incomeDocuments.length === 1 ? readIncome(incomeDocuments[0].incomeStatementJson) : null;
        const singleIncome = incomeCount === 1 ? (row.report ? summary?.paidGross ?? (row.status.empty ? 0 : null) : singleStatement?.currency === 'SEK' ? singleStatement.grossFare : null) : null;
        const incomeAmount = singleIncome !== null && Number.isFinite(singleIncome) ? formatDocumentAmount(singleIncome, 'SEK') : '–';
        const unresolvedIncome = possibleOverlap || otherDocuments.some(doc => doc.analysisState === 'manual_akarnet');
        const incomeText = unresolvedIncome ? 'Ej avstämt' : incomeAmount;
        const costs = !busy && costSnapshots?.year===year && costSnapshots.source===documents
          ? currentMonthlyCost(costSnapshots.rows.find(m=>m.month===row.key),monthDocuments) : null;
        const costText = bankMonth?formatDocumentAmount(bankMonth.confirmedAmount,'SEK'):costs?.total == null ? '–' : formatDocumentAmount(costs.total, 'SEK');
        const costIncomplete = costs?.incomplete ?? false;
        return <article key={row.key} className="taxora-month-item">
          <h3 className="taxora-month-heading">
            <button type="button" className="taxora-month-toggle taxora-month-overview-toggle" aria-expanded={open} aria-controls={'taxora-month-' + row.key}
              onClick={() => setExpanded(old => old.includes(row.key) ? old.filter(key => key !== row.key) : [...old, row.key])}>
              <span className="taxora-month-top"><span className="taxora-month-name">{row.label}</span>
                <span className="taxora-month-right"><StatusChip status={monthStatus}/>
                  <svg className={open ? 'taxora-month-chevron is-open' : 'taxora-month-chevron'} width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><path d="m6 9 6 6 6-6"/></svg>
                </span>
              </span>
              <span className="taxora-month-overview-values">
                <span className="taxora-month-overview-value">
                  <small>Intäkter <span className="taxora-overview-qualifier">(inkört)</span></small>
                  <strong className={incomeText === '–' || unresolvedIncome ? 'taxora-overview-muted' : undefined} title={incomeText}>{incomeText}</strong>
                </span>
                <span className="taxora-month-overview-value">
                  <small>{bankMonth?'Bekräftat från bank':'Underlagsutgifter'}{!bankMonth&&(!costs && hasDocuments ? <span className="taxora-overview-qualifier"> · ej aktuell</span> : costIncomplete ? <span className="taxora-overview-qualifier"> · ofullständigt</span> : null)}</small>
                  <strong className={costText === '–' ? 'taxora-overview-muted' : undefined} title={costText}>{costText}</strong>
                  
                </span>
              </span>
            </button>
          </h3>
          <div id={'taxora-month-' + row.key} hidden={!open} className="taxora-month-detail">
            {open && <>
              {incomeCount > 0 && <section className="taxora-income-section">
                <h4>Intäktsunderlag <span className="taxora-section-count">{singleIncome !== null ? "Inkört: " + formatDocumentAmount(singleIncome, "SEK") : incomeCount + " st"}</span></h4>
                {row.report && <div className="taxora-month-report taxora-compact-report">
                  <div className="taxora-compact-report-row">
                    <button type="button" className="taxora-report-summary" aria-expanded={reportOpen} onClick={() => setExpandedReports(old => old.includes(row.key) ? old.filter(k => k !== row.key) : [...old,row.key])}>
                      <IncomeSourceIcon source="akarnet"/><span className="taxora-report-name"><strong>Åkarnet</strong><small>Månadsrapport</small></span>
                      <strong className="taxora-report-amount">{summary ? money(summary.paidGross) : row.status.empty ? '0 kr' : '–'}</strong>
                      <svg className={reportOpen ? 'taxora-month-chevron is-open' : 'taxora-month-chevron'} width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><path d="m6 9 6 6 6-6"/></svg>
                    </button>
                    <ReportActionsMenu name="Åkarnet" downloadUrl={(detail?.hasFile ?? row.report.hasFile) ? reportDownloadUrl(row.report.id) : undefined}/>
                  </div>
                  {reportOpen && <div className="taxora-report-expanded">
                    <div className="taxora-month-metrics" style={{gridTemplateColumns:"repeat(2, minmax(0, 1fr))"}}>
                      <span><small>Totalt inkört</small><strong>{summary ? money(summary.paidGross) : row.status.empty ? '0 kr' : '–'}</strong></span>
                      <span><small>Moms (6 %)</small><strong>{summary ? money(summary.paidVat) : row.status.empty ? '0 kr' : '–'}</strong></span>
                    </div>
                    <StatusChip status={row.status}/>
                    <small>Belopp avser registrerade appbetalningar, inte nödvändigtvis all försäljning.</small>
                    {detail?.manualUpload && <small>Manuellt uppladdad rapport – kontrollera hela perioden.</small>}
                    {(detail?.hasFile ?? row.report.hasFile) && <a className="taxora-download-month" href={reportDownloadUrl(row.report.id)} download aria-label={`Ladda ned Excel-underlag för ${row.label}`}><MonthIcon name="download"/> Ladda ned original</a>}
                  </div>}
                  <SalesApprovalCard reportId={row.report.id} refreshKey={detail?.status}/>
                </div>}
                {incomeDocuments.map(doc => <IncomeStatementCard key={doc.id} json={doc.incomeStatementJson} fileName={doc.fileName} originalUrl={'/api/accounting-documents/' + encodeURIComponent(doc.id) + '/original'} busy={busy} onRetry={doc.status === "needs_review" ? () => retryDocument(doc.id) : undefined} onRemove={doc.status === "needs_review" ? () => removeDocument(doc.id) : undefined}/>)}
                {possibleOverlap && <small className="taxora-overlap-note">Intäkter visas separat tills eventuella överlappningar har kontrollerats.</small>}
                {!busy && <TaxiIncomeStatus month={row.key} refreshKey={JSON.stringify([row.report?.id,detail?.status,detail?.summary, incomeDocuments.map(d=>[d.id,d.revision,d.status,d.incomeStatementJson]),paymentRefresh,bankRevision])}/> }
              </section>}
              {bankMonth&&<BankReconciliationSummary month={bankMonth}/>}
              {!hasDocuments && <p className="taxora-doc-empty">Inga underlag ännu.</p>}
              {!busy && !documentsLoading && !documentsFailed && <ExpenseDecisionSummary month={row.key}
                documents={documents} refresh={paymentRefresh+bankRevision}/>}
              <MonthlyPaymentConfirmation month={row.key} documents={documents} refresh={paymentRefresh+bankRevision}
                busy={busy} onChanged={paymentChanged}/>
              {hasDocuments && <MonthlyDocuments paymentRefresh={paymentRefresh} onPaymentChanged={paymentChanged} onPlacementChanged={reloadDocuments} documents={otherDocuments} summary={costs} months={documentMonths} onUpdate={updateDocument} onRemove={removeDocument} busy={busy} onAllocate={allocateDocument} onConfirmLoan={confirmLoanDocument} onConfirmLease={confirmLeaseDocument} onCorrectCategory={correctCategory} bankMonth={row.key} bankRefresh={bankRevision} onBankChanged={paymentChanged}/>}
            </>}
          </div>
        </article>;
      })}
    </div>
    {year === currentYear && rows.length > 6 && <button type="button" className="taxora-show-months" onClick={() => setShowAll(value => !value)}>
      {showAll ? 'Visa färre månader' : `Visa alla månader (${rows.length})`} <span aria-hidden="true">›</span>
    </button>}
    </>}
    <p className="taxora-report-hint">Preliminära belopp, inte bokförda. Bekräftat från bank omfattar endast bekräftade företagsköp i kontoutdraget. Underlagsutgifter visas separat och ska inte adderas till bankbeloppet.</p>
    </section>
  </div>;
}
