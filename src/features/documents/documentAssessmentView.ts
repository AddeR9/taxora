import type {DocumentCostAssessment} from '@/features/documents/costSummary';

// The API owns the decisions. These labels only translate its read model.
export type PortalDocumentAssessment = {
  revision:string;
  assessment:{costCategory:string|null;classificationState:string;vatState:string;accountHint:string|null;reviewIssues:string[];hasPosting:boolean;supplierCategorySuggestion?:string|null};
  costAssessment:DocumentCostAssessment;
  dates:{documentDate:string|null;documentDateKind:string;documentMonth:string|null;dueDate:string|null;servicePeriodStart:string|null;servicePeriodEnd:string|null;invoiceDateFactsState:string};
  supplierIdentity:string|null;
  reviewState:string;
};
export const categoryNames:Record<string,string>={fuel:'Drivmedel',vehicle_insurance:'Bilförsäkring',vehicle_repair:'Bilservice och reparation',vehicle_wash:'Biltvätt',vehicle_lease:'Leasing',vehicle_tax_or_fee:'Fordonsskatt / avgift',congestion_tax:'Trängselskatt',mobile_phone:'Mobiltelefon',accounting_service:'Redovisningstjänster',complex:'Komplex transaktion',unknown:'Okänd kostnadstyp'};
const supplierCategoryNames:Record<string,string>={insurance:'Försäkring',telephony:'Telefoni',car_wash:'Biltvätt',tyres:'Däck',inspection:'Besiktning',parking:'Parkering',fuel_or_vehicle_purchase:'Drivmedel eller bilinköp',service_or_parts:'Bilservice eller reservdelar',charging:'Laddning',vehicle_tax_or_fee:'Fordonsskatt eller avgift'};
export function supplierCategoryLabel(value:PortalDocumentAssessment|null){
  const key=value?.assessment.supplierCategorySuggestion;
  return key ? supplierCategoryNames[key]??null : null;
}
const reviewNames:Record<string,string>={excluded:'Exkluderat',posted:'Kontering godkänd',reviewed:'Granskat',processing:'Bearbetas',analysis_failed:'Analysen misslyckades',unverified_report:'Manuell rapport – ej verifierad',needs_review:'Ej granskat',unknown:'Status okänd'};
const classificationNames:Record<string,string>={identified:'Identifierad kostnadstyp',special_review:'Särskild bedömning',pending:'Klassificering pågår',failed:'Klassificering misslyckades',test_document:'Testunderlag',unknown:'Okänd kostnadstyp',not_applicable:'Ej tillämpligt'};
export function currentPortalAssessment(value:PortalDocumentAssessment|null|undefined,revision:string|undefined){
  return value && revision && value.revision===revision && value.costAssessment.revision===revision ? value : null;
}
export function portalAssessmentLabels(value:PortalDocumentAssessment){
  const supplierSuggestion=supplierCategoryLabel(value);
  return {
    category:supplierSuggestion??(value.assessment.costCategory ? categoryNames[value.assessment.costCategory]??'Okänd kostnadstyp' : 'Ingen identifierad kostnadstyp'),
    classification:supplierSuggestion?'Föreslagen från leverantör':classificationNames[value.assessment.classificationState]??'Status okänd',
    review:reviewNames[value.reviewState]??'Status okänd'
  };
}
