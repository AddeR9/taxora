// UI receipt and processing status, never an accounting approval.
export type UploadProgress={completed:number;total:number};
type Input={progress:UploadProgress|null;processing:number;pendingBanks:number;intakePending?:number;receipt:string;hasError:boolean;needsReview:boolean};
type Feedback={tone:'working'|'received'|'neutral';title:string;detail:string};
export function getUploadFeedback(input:Input):Feedback|null {
  const {progress,processing,pendingBanks,intakePending=0,receipt,hasError,needsReview}=input;
  if(progress) return {tone:'working',title:'Bearbetar dina underlag',
    detail:progress.completed<progress.total
      ? 'Fil '+Math.min(progress.completed+1,progress.total)+' av '+progress.total
      : 'Uppdaterar din översikt.'};
  if(processing>0) return {tone:'working',title:'Taxora sorterar dina underlag',
    detail:processing===1?'1 underlag bearbetas. Du kan lämna sidan.':processing+' underlag bearbetas. Du kan lämna sidan.'};
  if(pendingBanks>0) return {tone:'neutral',title:'Kontoutdrag att komplettera',detail:'Slutför kontokopplingen nedan.'};
  if(intakePending>0)return {tone:'neutral',title:'Underlag mottagna',detail:intakePending===1?'Vi kontrollerar underlaget åt dig. Du får ett meddelande när det är klart.':`${intakePending} underlag kontrolleras. Du får ett meddelande när de är klara.`};
  if(receipt) return {tone:hasError||needsReview?'neutral':'received',title:hasError||needsReview?'Underlag mottagna':'Uppladdning klar',detail:receipt};
  return null;
}
