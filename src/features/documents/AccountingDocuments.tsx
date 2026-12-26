import {LocalExpenseType} from './LocalExpenseType';
import { useEffect, useRef, useState } from 'react';
import { bankApi } from '@/features/bank/bankApi';
import type {BankRow} from '@/features/bank/bankApi';
import { DocumentBankEvidence } from '@/features/documents/DocumentBankEvidence';
import type { DragEvent } from 'react';
import { IncomeStatementCard } from '@/features/documents/IncomeStatementCard';
import { CostCategoryIcon, TaxoraIcon } from '@/shared/ui/TaxoraIcon';
import { InvoiceAllocationCard } from '@/features/documents/InvoiceAllocationCard';
import { LeaseCard } from '@/features/documents/LeaseCard';
import { LoanFinancingCard } from '@/features/documents/LoanFinancingCard';
import { ExpensePreviewCard } from '@/features/documents/ExpensePreviewCard';
import { CategoryOverrideEditor } from '@/features/documents/CategoryOverrideEditor';
import { PaymentDetailsPanel } from '@/features/documents/PaymentDetailsPanel';
import { PlacementReview } from '@/features/documents/PlacementReview';
import { PaymentConfirmationCard } from '@/features/documents/PaymentConfirmationCard';
import type { LineAllocation, SavedAllocation, FinancingView, LeaseView } from '@/features/documents/accountingDocumentsApi';
import { ReportActionsMenu } from '@/shared/ui/ReportActionsMenu';
import { getUploadFeedback } from '@/features/documents/uploadFeedback';
import type { UploadProgress } from '@/features/documents/uploadFeedback';
import type { MonthlyCostSummary } from '@/features/documents/costSummary';
import {currentPortalAssessment,portalAssessmentLabels,supplierCategoryLabel} from '@/features/documents/documentAssessmentView';
import { isCostDocument, isPrivateDocument, confirmedAllocation, isFinancingDocument, isLeaseDocument, formatDocumentAmount, formatDocumentDate } from '@/features/documents/costSummary';
import { kindLabels, monthLabel, isIncomeDocument } from '@/features/documents/documents-core';
import type { DraftDocument, DocumentKind } from '@/features/documents/documents-core';

// Shared cross-feature document types/helpers live in documents-core.ts; re-exported
// here so existing imports of './AccountingDocuments' keep working unchanged.
export type { DocumentKind, DraftDocument } from '@/features/documents/documents-core';
export { kindLabels, monthLabel, isIncomeDocument } from '@/features/documents/documents-core';

const supported = /\.(pdf|jpe?g|png|webp|xls|xlsx|csv)$/i;
const manualReport = (doc: DraftDocument) => doc.analysisState === "manual_akarnet";

export function DocumentUpload({ documents, onAdd, onUpdate, onRemove, onRetry, months, busy, error, uploadNotice, uploadProgress, pendingBankCount, intakePending, onReload, uploadRequest = 0 }: {
  documents: DraftDocument[];
  onAdd: (files: File[]) => void;
  busy: boolean; error: string; uploadNotice: string; onReload: () => void;
  uploadProgress:UploadProgress|null;pendingBankCount:number;intakePending:number;
  onUpdate: (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => void;
  onRemove: (id: string) => void;
  onRetry: (id: string) => void;
  months: string[];
  uploadRequest?: number;
}) {
  const fileInput = useRef<HTMLInputElement>(null);
  const cameraInput = useRef<HTMLInputElement>(null);
  const attachDialog = useRef<HTMLDialogElement>(null);
  const seenUploadRequest = useRef(uploadRequest);
  const openAttach = () => { if (!attachDialog.current?.open) attachDialog.current?.showModal(); };
  useEffect(() => {
    if (uploadRequest === seenUploadRequest.current) return;
    seenUploadRequest.current = uploadRequest;
    if (!attachDialog.current?.open) attachDialog.current?.showModal();
  }, [uploadRequest]);
  const chooseAttachment = (input: HTMLInputElement | null) => {
    if (busy) return;
    attachDialog.current?.close();
    input?.click();
  };
  const [dragging, setDragging] = useState(false);
  const [notice, setNotice] = useState('');
  const processing = documents.filter(doc => doc.analysisState === 'queued' || doc.analysisState === 'processing');
  const adminReview=documents.filter(doc=>doc.adminReviewPending&&!isCostDocument(doc)&&!isPrivateDocument(doc));
  const unassigned = documents.filter(doc => (!doc.month || !months.includes(doc.month)) && !adminReview.some(p=>p.id===doc.id) && !isIncomeDocument(doc) && !manualReport(doc) && !processing.some(p => p.id === doc.id));
  const unassignedIncome = documents.filter(doc => isIncomeDocument(doc) && (!doc.month || !months.includes(doc.month)));
  const unassignedReports = documents.filter(doc => manualReport(doc) && (!doc.month || !months.includes(doc.month)));
  const feedback=getUploadFeedback({progress:uploadProgress,processing:processing.length,pendingBanks:pendingBankCount,intakePending:intakePending+adminReview.length,
    receipt:uploadNotice,hasError:!!error||!!notice,needsReview:unassigned.length>0||unassignedIncome.length>0||unassignedReports.length>0||documents.some(doc=>doc.analysisState==='failed'||doc.analysisState==='manual_akarnet'||(isIncomeDocument(doc)&&!doc.incomeStatementJson))});
  const add = (files: FileList | null) => {
    if (busy || !files?.length) return;
    const all = Array.from(files);
    const accepted = all.filter(file => supported.test(file.name) && file.size > 0 && file.size <= 25 * 1024 * 1024);
    const rejected = all.filter(file => !accepted.includes(file));
    setNotice(rejected.map(file => file.name + ': filen stöds inte, är tom eller överstiger 25 MB.').join(' · '));
    if (accepted.length) onAdd(accepted);
  };
  const drop = (event: DragEvent<HTMLDivElement>) => {
    event.preventDefault(); setDragging(false); add(event.dataTransfer.files);
  };
  return <section className="taxora-doc-upload" aria-labelledby="taxora-doc-title">
    <span className="portal-step">STEG 1</span>
    <h2 id="taxora-doc-title">Bifoga underlag</h2>
    <p>Bifoga kvitton, fakturor, kontoutdrag och månadsrapporter.</p>
    <div className={'taxora-drop-area' + (dragging ? ' is-dragging' : '')} aria-busy={!!uploadProgress}
      onDragOver={event => { event.preventDefault(); setDragging(true); }}
      onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDragging(false); }}
      onDrop={drop}>
      {uploadProgress?<span className="taxora-upload-spinner taxora-upload-spinner-large" aria-hidden="true"/>:<TaxoraIcon name="upload" size={34}/>}
      <strong>{uploadProgress?'Tar emot dina underlag':'Ladda upp dina underlag'}</strong>
      <span>{uploadProgress?'Taxora läser och sparar dina filer.':'Dra och släpp dina filer. Taxora sorterar dem åt dig.'}</span>
      <input ref={fileInput} type="file" hidden multiple accept=".pdf,.jpg,.jpeg,.png,.webp,.xls,.xlsx,.csv" onChange={event => { add(event.target.files); event.target.value = ''; }} />
      <input ref={cameraInput} type="file" hidden accept="image/*" capture="environment" onChange={event => { add(event.target.files); event.target.value = ''; }} />
      <button type="button" className="taxora-doc-primary taxora-doc-confirm taxora-attach-trigger" disabled={busy} aria-haspopup="dialog" onClick={openAttach}>{uploadProgress?'Bearbetar …':<><TaxoraIcon name="camera" size={20}/><TaxoraIcon name="document" size={20}/> Bifoga underlag</>}</button>
      <dialog ref={attachDialog} className="taxora-attach-dialog" aria-labelledby="taxora-attach-title" onClick={event => { if (event.target === event.currentTarget) attachDialog.current?.close(); }}>
        <div className="taxora-attach-dialog-head"><h2 id="taxora-attach-title">Bifoga underlag</h2><button type="button" className="taxora-attach-dialog-close" aria-label="Stäng" onClick={() => attachDialog.current?.close()}>×</button></div>
        <button type="button" className="taxora-attach-dialog-choice" disabled={busy} onClick={() => chooseAttachment(cameraInput.current)}><TaxoraIcon name="camera" size={24}/> Fotografera kvitto</button>
        <button type="button" className="taxora-attach-dialog-choice" disabled={busy} onClick={() => chooseAttachment(fileInput.current)}><TaxoraIcon name="document" size={24}/> Välj filer</button>
        {busy && <p role="status">Bearbetar underlag …</p>}
      </dialog>
      <small>PDF, bilder, Excel och CSV · Max 25 MB (kontoutdrag Excel 2 MB)</small>
    </div>
    <p className="taxora-doc-preview-note">Dina underlag sparas. Om du har en ansluten redovisningsbyrå delas de även med byrån.</p>
    {busy && !uploadProgress && <p role="status">Bearbetar underlag …</p>}
    {error && <div role="alert" className="taxora-doc-message taxora-doc-message-error"><strong>Något behöver åtgärdas</strong><span>{error}</span><button type="button" className="taxora-doc-link" disabled={busy} onClick={onReload}>Uppdatera listan</button></div>}
    {notice && <p role="alert" className="taxora-doc-notice">{notice}</p>}
    {feedback && <div role="status" aria-live="polite" aria-atomic="true" className={'taxora-upload-feedback taxora-upload-feedback-'+feedback.tone}>
      {feedback.tone==='working'?(!uploadProgress&&<span className="taxora-upload-spinner" aria-hidden="true"/>):
        feedback.tone==='received'?<svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><circle cx="12" cy="12" r="9"/><path d="m8 12 3 3 5-6"/></svg>:<TaxoraIcon name="document" size={26}/>}
      <div><strong>{feedback.title}</strong><span>{feedback.detail}</span></div>
    </div>}
    {adminReview.length>0&&<details className="taxora-doc-message"><summary>Dokument under kontroll</summary>{adminReview.map(doc=><div key={doc.id} className="taxora-doc-review-row"><strong className="taxora-doc-filename">{doc.fileName}</strong><DocumentFileLink id={doc.id}/><button type="button" className="taxora-doc-link taxora-doc-remove" disabled={busy} onClick={()=>onRemove(doc.id)}>Ta bort</button></div>)}</details>}
    {unassignedIncome.length > 0 && <div className="taxora-doc-review"><h3>Intäktsunderlag som behöver åtgärdas</h3>{unassignedIncome.map(doc => <IncomeStatementCard key={doc.id} json={doc.incomeStatementJson} fileName={doc.fileName} originalUrl={'/api/accounting-documents/' + encodeURIComponent(doc.id) + '/original'} busy={busy} onRetry={doc.status === 'needs_review' ? () => onRetry(doc.id) : undefined} onRemove={doc.status === 'needs_review' ? () => onRemove(doc.id) : undefined} unplaced />)}</div>}
    {unassignedReports.length > 0 && <div className="taxora-doc-review"><h3>Uppladdade Åkarnet-rapporter</h3>{unassignedReports.map(doc => <ManualReportRow key={doc.id} doc={doc} busy={busy} onRemove={onRemove}/>)}</div>}
    {unassigned.length > 0 && <div className="taxora-doc-review">
      <h3>{unassigned.length} underlag behöver din hjälp</h3><p>Komplettera bara de uppgifter som inte kunde identifieras.</p>
      {unassigned.map(doc => <div key={doc.id} className="taxora-doc-review-row">
        <strong className="taxora-doc-filename">{doc.fileName}</strong><small>{doc.analysisState === "failed" ? "Vi kunde inte läsa underlaget" : doc.analysisState === "manual" ? "Uppgifter behöver kompletteras" : "Datum eller dokumenttyp behöver kontrolleras"}</small>
        <label>Dokumenttyp<select disabled={busy} value={doc.kind} onChange={e => onUpdate(doc.id, { kind: e.target.value as DocumentKind })}>{Object.entries(kindLabels).map(([key,label]) => <option value={key} key={key}>{label}</option>)}</select></label>
        <label>Månad<select disabled={busy} value="" onChange={e => onUpdate(doc.id, { month: e.target.value })}><option value="">Välj månad</option>{months.map(month => <option value={month} key={month}>{monthLabel(month)}</option>)}</select></label>
        <button type="button" className="taxora-doc-link taxora-doc-remove" disabled={busy} onClick={() => onRemove(doc.id)}>Ta bort</button>
      </div>)}
    </div>}
  </section>;
}

function DocumentFileLink({ id }: { id: string }) {
  return <a href={'/api/accounting-documents/' + encodeURIComponent(id) + '/original'} download>Ladda ned original</a>;
}

function ManualReportRow({ doc, busy, onRemove }: { doc: DraftDocument; busy: boolean; onRemove: (id: string) => void }) {
  const [confirm, setConfirm] = useState(false);
  return <div className="taxora-doc-list-item">
    <div className="taxora-doc-file"><strong className="taxora-doc-filename">{doc.fileName}</strong>
      <small>Åkarnet · Uppladdad rapport</small>
      <small>{doc.month ? monthLabel(doc.month) + ' (preliminär period)' : 'Rapportperiod kunde inte fastställas'}</small>
      <small>Rapporten behöver kontrolleras innan den räknas med i bokföringen.</small>
    </div>
    <div className="taxora-doc-menu"><DocumentFileLink id={doc.id}/>
      {confirm ? <><span>Ta bort från aktiva underlag? Originalet bevaras.</span><button type="button" disabled={busy} onClick={() => setConfirm(false)}>Avbryt</button><button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => onRemove(doc.id)}>Bekräfta borttagning</button></> :
      <button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => setConfirm(true)}>Ta bort underlag</button>}
    </div>
  </div>;
}

export function MonthlyDocuments({ documents, summary, months, onUpdate, onRemove, busy, onAllocate, onConfirmLoan, onConfirmLease, onCorrectCategory, bankMonth, bankRefresh, onBankChanged, paymentRefresh, onPaymentChanged, onPlacementChanged }: {
  documents: DraftDocument[]; summary: MonthlyCostSummary | null; months: string[]; busy: boolean;
  paymentRefresh?:number; onPaymentChanged?:()=>void; onPlacementChanged?:()=>void;
  onUpdate: (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => void;
  onRemove: (id: string) => void;
  onAllocate: (id: string, revision: string, choices: LineAllocation[]) => Promise<{revision: string; allocation: SavedAllocation}>;
  onConfirmLease:(id:string,revision:string)=>Promise<{revision:string;lease:LeaseView}>;
  onCorrectCategory:(id:string,revision:string,category:string|{localName:string|null})=>Promise<void>;
  bankMonth?:string; bankRefresh?:number; onBankChanged?:()=>void;
  onConfirmLoan: (id:string, revision:string,registerLoan?:boolean,registerVehicle?:boolean,existingLoanId?:string,existingLoanRevision?:string)=>Promise<{revision:string;financing:FinancingView}>;
}) {
  const [filter, setFilter] = useState<'all' | 'receipt' | 'invoice'>('all');
  const signature=JSON.stringify([bankMonth,bankRefresh,documents.map(d=>[d.id,d.revision,d.analysisState])]);
  const [bankEvidence,setBankEvidence]=useState<{signature:string;available:boolean;rows:BankRow[]}|null>(null);
  useEffect(()=>{
    if(!bankMonth||busy)return;
    let active=true;
    bankApi.documentMatches(bankMonth).then(result=>{if(active)setBankEvidence({signature,...result});})
      .catch(()=>{if(active)setBankEvidence({signature,available:false,rows:[]});});
    return()=>{active=false;};
  },[signature,busy]);
  const currentEvidence=bankEvidence?.signature===signature?bankEvidence:null;
  const [editing, setEditing] = useState<string | null>(null);
  const [paymentDetails,setPaymentDetails] = useState<string|null>(null);
  const uploadedReports = documents.filter(manualReport);
  const ordinary = documents.filter(doc => !isIncomeDocument(doc) && !manualReport(doc) && !doc.placement && !(doc.adminReviewPending&&!isCostDocument(doc)&&!isPrivateDocument(doc)));
  const financing = ordinary.filter(isFinancingDocument);
  const leases=ordinary.filter(isLeaseDocument);
  const costs = ordinary.filter(doc=>isCostDocument(doc)&&!isFinancingDocument(doc)&&!isLeaseDocument(doc));
  const privateDocs = ordinary.filter(isPrivateDocument);
  const other = ordinary.filter(doc => !isCostDocument(doc) && !isPrivateDocument(doc) && !isFinancingDocument(doc) && !isLeaseDocument(doc));
  const proposed = other.filter(doc=>!!supplierCategoryLabel(currentPortalAssessment(doc.portalAssessment,doc.revision)));
  const remainingOther = other.filter(doc=>!proposed.includes(doc));
  const showFilters = costs.length >= 5 && new Set(costs.map(doc => doc.kind)).size > 1;
  const visible = costs.filter(doc => !showFilters || filter === 'all' || doc.kind === filter);
  const renderDocument = (doc: DraftDocument) => {
    const canEdit = doc.status === 'needs_review' && !['queued','processing'].includes(doc.analysisState);
    const canViewPayment = !!doc.revision && (doc.kind==='receipt'||doc.kind==='invoice') &&
      doc.currency==='SEK' && doc.analysisState==='sorted' && !doc.financing && !doc.lease && !doc.invoiceAllocation;
    const name = doc.supplier || doc.fileName;
    const portal = currentPortalAssessment(doc.portalAssessment,doc.revision);
    const labels = portal ? portalAssessmentLabels(portal) : null;
    const allocation = confirmedAllocation(doc);
    const displayAmount = allocation && allocation.businessAmount > 0 ? allocation.businessAmount : doc.grossAmount;
    return <div className="taxora-compact-report taxora-month-report" key={doc.id}>
      <div className="taxora-compact-report-row">
        <div className="taxora-cost-row">
          <CostCategoryIcon category={doc.financing ? "financing" : doc.lease ? "vehicle_lease" : portal?.assessment.costCategory && portal.assessment.costCategory !== "unknown" ? portal.assessment.costCategory : portal?.assessment.supplierCategorySuggestion}/>
          <span className="taxora-report-name"><strong>{name}</strong><small>{[formatDocumentDate(doc.documentDate), doc.lease?'Leasing':doc.financing?'Låneavi':portal?.assessment.costCategory&&portal.assessment.costCategory!=='unknown'?labels?.category:kindLabels[doc.kind]].filter(Boolean).join(' · ')}</small></span>
          {displayAmount != null && Number.isFinite(displayAmount) && <strong className="taxora-report-amount">{formatDocumentAmount(displayAmount, doc.currency)}</strong>}
        </div>
        <ReportActionsMenu name={name} downloadUrl={'/api/accounting-documents/' + encodeURIComponent(doc.id) + '/original'} busy={busy}
          onEdit={canEdit ? () => {setPaymentDetails(null);setEditing(old => old === doc.id ? null : doc.id);} : undefined}
          onPaymentDetails={canViewPayment ? () => {setEditing(null);setPaymentDetails(old=>old===doc.id?null:doc.id);} : undefined}
          onRemove={doc.status === 'needs_review' ? () => onRemove(doc.id) : undefined}
          removalNote={doc.status === 'reviewed' ? 'Granskat underlag – kontakta byrån vid ändring.' : undefined}/>
      </div>
      {doc.booking&&doc.revision&&<PaymentConfirmationCard key={doc.id+':'+doc.revision} id={doc.id} revision={doc.revision} kind={doc.kind}
        documentDate={doc.documentDate} booking={doc.booking} endpoint={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/confirm-payment'}
        onChanged={()=>onPlacementChanged?.()}/>}
      {canEdit&&doc.expenseDiscovery&&doc.revision&&!doc.hasPosting&&!doc.financing&&!doc.lease&&!doc.invoiceAllocation&&!isPrivateDocument(doc)&&
        <LocalExpenseType key={doc.id+doc.revision} value={doc.expenseDiscovery} busy={busy}
          save={name=>onCorrectCategory(doc.id,doc.revision!,{localName:name})}/>}
      {bankMonth&&!isPrivateDocument(doc)&&doc.revision&&<DocumentBankEvidence doc={doc} evidence={currentEvidence} category={portal?.assessment.costCategory??portal?.assessment.supplierCategorySuggestion} displayAmount={displayAmount} busy={busy} onChanged={onBankChanged}/>}
      {(portal||doc.invoiceAllocation||doc.financing||doc.lease||doc.expenseValidation)&&<details className="taxora-document-assessment taxora-underlag-details"><summary>Visa underlagsdetaljer</summary>
      {labels&&portal&&<small>{labels.category} · {labels.review} · {labels.classification}{portal.dates.dueDate?' · Förfallodatum '+portal.dates.dueDate:''}</small>}
      {doc.invoiceAllocation && !doc.hasPosting && <InvoiceAllocationCard key={doc.id + ':' + doc.revision} doc={doc} busy={busy} onSave={onAllocate}/>}
      {doc.financing && !doc.hasPosting && <LoanFinancingCard key={doc.id+':'+doc.revision} doc={doc} busy={busy} onConfirm={onConfirmLoan}/>}
      {doc.lease && !doc.hasPosting && <LeaseCard key={doc.id+':'+doc.revision} doc={doc} busy={busy} onConfirm={onConfirmLease}/>}
      {!doc.lease && !doc.financing && !doc.invoiceAllocation && doc.expenseValidation && !doc.hasPosting && <ExpensePreviewCard key={doc.id + ":" + (doc.revision ?? "")} doc={doc} busy={busy}/>}
      </details>}
      {canViewPayment && paymentDetails===doc.id && <PaymentDetailsPanel key={doc.id+':'+doc.revision}
        id={doc.id} revision={doc.revision!} refresh={paymentRefresh} onChanged={onPaymentChanged} onClose={()=>setPaymentDetails(null)}/>}
      {canEdit && editing === doc.id && <div className="taxora-doc-edit">
        {doc.categoryCorrection && doc.revision && <CategoryOverrideEditor key={doc.id+":"+doc.revision} value={doc.categoryCorrection} busy={busy} onSave={category=>onCorrectCategory(doc.id,doc.revision!,category)}/>}
        <label>Dokumenttyp<select disabled={busy} value={doc.kind} onChange={e => onUpdate(doc.id, {kind:e.target.value as DocumentKind})}>{Object.entries(kindLabels).map(([key,label]) => <option key={key} value={key}>{label}</option>)}</select></label>
        <label>Flytta till månad<select disabled={busy} value={doc.month} onChange={e => onUpdate(doc.id, {month:e.target.value})}><option value="">Behöver granskas</option>{months.map(month => <option key={month} value={month}>{monthLabel(month)}</option>)}</select></label>
        <button type="button" className="taxora-doc-link" onClick={() => setEditing(null)}>Stäng</button>
      </div>}
    </div>;
  };
  return <div className="taxora-month-documents">
    {onPlacementChanged && <PlacementReview documents={documents} busy={busy} onChanged={onPlacementChanged}/>}
    {uploadedReports.length > 0 && <><h3>Uppladdade Åkarnet-rapporter</h3>{uploadedReports.map(doc => <ManualReportRow key={doc.id} doc={doc} busy={busy} onRemove={onRemove}/>)}</>}
    <h3>Underlag <span className="taxora-section-count">{ordinary.length} st</span></h3>
    <details className="taxora-underlag-total"><summary>Underlagsutgifter{summary?.incomplete?' · ofullständigt':''}</summary><small>{summary?.total==null?'Summa saknas':formatDocumentAmount(summary.total,'SEK')} · preliminärt, ej bokfört</small>{!summary&&<small>Uppdatera för aktuell summa.</small>}</details>
    {showFilters && <div className="taxora-doc-filters" aria-label="Filtrera kostnadsunderlag">
      {([['all','Alla'],['receipt','Kvitton'],['invoice','Fakturor']] as const).map(([key,label]) => <button type="button" key={key} aria-pressed={filter === key} onClick={() => setFilter(key)}>{label}</button>)}
    </div>}
    {visible.length === 0 && <p className="taxora-doc-empty">{costs.length ? 'Inga underlag av den valda typen.' : financing.length||leases.length?'Inga övriga kostnadsunderlag':'Inga identifierade kostnadsunderlag'}</p>}
    {visible.map(renderDocument)}
    {financing.length > 0 && <section className="taxora-other-documents"><h3>Finansieringsunderlag <span className="taxora-section-count">{financing.length} st</span></h3>{financing.map(renderDocument)}</section>}
    {leases.length>0&&<section className="taxora-other-documents"><h3>Leasingunderlag <span className="taxora-section-count">{leases.length} st</span></h3>{leases.map(renderDocument)}</section>}
    {privateDocs.length > 0 && <section className="taxora-other-documents"><h3>Privata underlag <span className="taxora-section-count">{privateDocs.length} st</span></h3>{privateDocs.map(renderDocument)}</section>}
    {proposed.length > 0 && <section className="taxora-other-documents"><h3>Föreslagen kostnadstyp <span className="taxora-section-count">{proposed.length} st</span></h3><small className="taxora-cost-caption">Kontrollera vad som köpts. Beloppen är ännu inte med i underlagssumman.</small>{proposed.map(renderDocument)}</section>}
    {remainingOther.length > 0 && <section className="taxora-other-documents"><h3>Övriga underlag <span className="taxora-section-count">{remainingOther.length} st</span></h3>{remainingOther.map(renderDocument)}</section>}
  </div>;
}
