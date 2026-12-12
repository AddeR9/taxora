import type {BankRow} from '@/features/bank/bankApi';
import type {DraftDocument} from '@/features/documents/documents-core';

// Never display a confirmed match from an older revision as green. A stale
// link remains visible so the user can remove it. Only server matches are used.
export function documentBankRows(rows:readonly BankRow[],doc:Pick<DraftDocument,'id'|'revision'>):BankRow[]{
  return rows.filter(r=>r.documentMatch?.documentId===doc.id&&
    (r.documentMatch.state==='linked'||r.documentMatch.state==='stale'||
      (r.documentMatch.state==='suggested'&&!!doc.revision&&r.documentMatch.documentRevision===doc.revision)))
    .map(r=>r.documentMatch!.state==='linked'&&(!doc.revision||r.documentMatch!.documentRevision!==doc.revision)
      ?{...r,documentMatch:{...r.documentMatch!,state:'stale' as const}}:r);
}
