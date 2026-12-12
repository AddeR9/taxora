import type {BankCostMonth,BankSourceSummary} from './bankApi';
export function bankReconciliationSources(month:BankCostMonth):BankSourceSummary[]{
  return month.banks?.length?month.banks:[{...month,bankSource:'unknown'}];
}
export function linkedProgress(confirmed:number,linked:number):number{
  return confirmed>0?Math.max(0,Math.min(100,linked/confirmed*100)):0;
}
