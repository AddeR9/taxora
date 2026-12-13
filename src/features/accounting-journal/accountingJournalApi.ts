export type JournalLine = {lineNumber:number;account:string;debit:number;credit:number};
export type JournalEntry = {
  id:string; fiscalYearId:string; fiscalYear:number; month:number; registrationNumber:number;
  kind:0|1|2; accountingDate:string; economicDate:string; description:string;
  correctionReason:string|null; documentId:string; documentRevision:string;
  registeredBy:string;registeredAt:string;originalEntryId:string|null;originalRegistrationNumber:number|null;
  reversalId:string|null;replacementId:string|null;totalDebit:number;totalCredit:number;lines:JournalLine[];
};
export type JournalPage = {entries:JournalEntry[];nextAfterRegistrationNumber:number|null};
export async function readAccountingJournal(year:number,month:number|null,after:number,signal:AbortSignal):Promise<JournalPage>{
  const params=new URLSearchParams({year:String(year),after:String(after),pageSize:'50'});
  if(month!==null)params.set('month',String(month));
  const response=await fetch('/api/accounting-journal?'+params,{credentials:'include',cache:'no-store',signal});
  if(!response.ok)throw new Error('Journal unavailable');
  const data=await response.json() as JournalPage;
  if(!Array.isArray(data.entries))throw new Error('Invalid journal response');
  return data;
}
