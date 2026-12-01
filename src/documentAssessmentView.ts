import type {DocumentCostAssessment} from './costSummary';

// The API owns the decisions. These labels only translate its read model.
export type PortalDocumentAssessment = {
  revision:string;
  assessment:{costCategory:string|null;classificationState:string;vatState:string;accountHint:string|null;reviewIssues:string[];hasPosting:boolean};
  costAssessment:DocumentCostAssessment;
  dates:{documentDate:string|null;documentDateKind:string;documentMonth:string|null;dueDate:string|null;servicePeriodStart:string|null;servicePeriodEnd:string|null;invoiceDateFactsState:string};
  supplierIdentity:string|null;
  reviewState:string;
};
export const categoryNames:Record<string,string>={fuel:'Drivmedel',vehicle_insurance:'Bilförsäkring',vehicle_repair:'Bilservice och reparation',vehicle_wash:'Biltvätt',vehicle_lease:'Leasing',congestion_tax:'Trängselskatt',mobile_phone:'Mobiltelefon',accounting_service:'Redovisningstjänster',complex:'Komplex transaktion',unknown:'Okänd kostnadstyp'};
const reviewNames:Record<string,string>={excluded:'Exkluderat',posted:'Kontering godkänd',reviewed:'Granskat',processing:'Bearbetas',analysis_failed:'Analysen misslyckades',unverified_report:'Manuell rapport – ej verifierad',needs_review:'Ej granskat',unknown:'Status okänd'};
const classificationNames:Record<string,string>={identified:'Identifierad kostnadstyp',special_review:'Särskild bedömning',pending:'Klassificering pågår',failed:'Klassificering misslyckades',test_document:'Testunderlag',unknown:'Okänd kostnadstyp',not_applicable:'Ej tillämpligt'};
export function currentPortalAssessment(value:PortalDocumentAssessment|null|undefined,revision:string|undefined){
  return value && revision && value.revision===revision && value.costAssessment.revision===revision ? value : null;
}
export function portalAssessmentLabels(value:PortalDocumentAssessment){
  return {
    category:value.assessment.costCategory ? categoryNames[value.assessment.costCategory]??'Okänd kostnadstyp' : 'Ingen identifierad kostnadstyp',
    classification:classificationNames[value.assessment.classificationState]??'Status okänd',
    review:reviewNames[value.reviewState]??'Status okänd'
  };
}
