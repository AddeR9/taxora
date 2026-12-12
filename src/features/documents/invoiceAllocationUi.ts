// UI-only formatting. Original extracted text and amounts remain unchanged.
export function invoiceLineLabel(description:string|null,index:number) {
  const value=description?.trim();
  if (!value) return 'Fakturarad '+(index+1);
  return value
    .replace(/^Mobile subscription,?\s*/i,'Mobilabonnemang ')
    .replace(/^Automatic call opening fee$/i,'Avgift för automatisk öppning')
    .replace(/^Automatic reopening fee$/i,'Avgift för automatisk återöppning')
    .replace(/^International call charges$/i,'Utlandssamtal')
    .replace(/^Traffic charges$/i,'Trafikavgifter')
    .replace(/ device install(?:l)?ment$/i,' – delbetalning')
    .replace(/ install(?:l)?ment$/i,' – delbetalning')
    .replace(/^Install(?:l)?ment fee$/i,'Delbetalningsavgift')
    .replace(/^Reminder fee$/i,'Påminnelseavgift')
    .replace(/^Rounding$/i,'Avrundning');
}

export function validBusinessPercent(value:string) {
  return /^\d{1,3}$/.test(value) && Number(value)<=100;
}

export function grossAllocation(lines:{amount:number|null}[],values:Record<number,string>) {
  let total=0,business=0;
  for(let i=0;i<lines.length;i++){
    const amount=lines[i].amount, value=values[i]??'0';
    if(amount===null || !Number.isFinite(amount) || !validBusinessPercent(value))return null;
    const cents=Math.round(amount*100);
    const part=Math.sign(cents)*Math.floor((Math.abs(cents)*Number(value)+50)/100);
    if(!Number.isSafeInteger(cents*100)||!Number.isSafeInteger(total+cents)||!Number.isSafeInteger(business+part))return null;
    total+=cents;business+=part;
  }
  if(total<=0||business<0||business>total)return null;
  return {businessAmount:business/100,privateAmount:(total-business)/100,total:total/100};
}

export function applyPreviousChoices(values:Record<number,string>,choices:{index:number;businessPercent:number}[],lineCount:number) {
  const next={...values},applied:number[]=[];
  for(const choice of choices){
    if(!Number.isInteger(choice.index)||choice.index<0||choice.index>=lineCount||
      next[choice.index]!==undefined||!Number.isInteger(choice.businessPercent)||
      choice.businessPercent<0||choice.businessPercent>100)continue;
    next[choice.index]=String(choice.businessPercent);
    applied.push(choice.index);
  }
  return {values:next,applied};
}
