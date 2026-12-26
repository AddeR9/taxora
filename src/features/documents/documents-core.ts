import type { CategoryCorrectionView } from '@/features/documents/CategoryOverrideEditor';
import type { ExpenseValidation, ExpenseGuidance, InvoiceAllocationView, FinancingView, LeaseView } from '@/features/documents/accountingDocumentsApi';
import type { DocumentCostAssessment } from '@/features/documents/costSummary';
import type { PortalDocumentAssessment } from '@/features/documents/documentAssessmentView';

// Cross-feature document core: shared by the customer-portal document UI
// (AccountingDocuments.tsx) as well as the bank and agency-portal features,
// which only need these types/helpers and not the document UI components.
export type DocumentKind = 'receipt' | 'invoice' | 'other';
export type PlacementView = { id: string; state: 'proposed' | 'needs_payment_answer'; label: string; category: string; deductibleVat: number; paymentEvidence?: string | null; checkedByTaxora: boolean; canDecide: boolean };
export type DraftDocument = { booking?: import('./PaymentConfirmationCard').BookingView | null; placement?: PlacementView | null; expenseDiscovery?:import('./LocalExpenseType').Discovery|null; id: string; fileName: string; month: string; kind: DocumentKind; analysisState: string; status: string; adminReviewPending?:boolean; supplier?: string | null; documentDate?: string | null; grossAmount?: number | null; vatAmount?: number | null; currency?: string | null; incomeStatementJson?: string | null; expenseValidation?: ExpenseValidation | null; expenseAccountHint?: string | null; expenseGuidance?: ExpenseGuidance | null; revision?: string; costAssessment?: DocumentCostAssessment | null; portalAssessment?: PortalDocumentAssessment | null; hasPosting?: boolean; categoryCorrection?: CategoryCorrectionView | null; invoiceAllocation?: InvoiceAllocationView | null; financing?: FinancingView | null; lease?: LeaseView | null };
export const kindLabels: Record<DocumentKind, string> = { receipt: 'Kvitto', invoice: 'Faktura', other: 'Övrigt' };
export const monthLabel = (key: string) => {
  const [year, month] = key.split('-').map(Number);
  const label = new Intl.DateTimeFormat('sv-SE', { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(Date.UTC(year, month - 1, 1)));
  return label.charAt(0).toUpperCase() + label.slice(1);
};
export const isIncomeDocument = (doc: DraftDocument) => doc.analysisState === 'income_review' || !!doc.incomeStatementJson;
