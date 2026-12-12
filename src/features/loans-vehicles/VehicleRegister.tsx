import { useEffect,useState } from 'react';
import { listBusinessVehicles,createBusinessVehicle } from '@/features/loans-vehicles/vehicleRegisterApi';
import type { BusinessVehicle } from '@/features/loans-vehicles/vehicleRegisterApi';

export function VehicleRegister(){
  const [vehicles,setVehicles]=useState<BusinessVehicle[]>([]);
  const [loading,setLoading]=useState(true),[busy,setBusy]=useState(false),[error,setError]=useState('');
  const [form,setForm]=useState(false),[registration,setRegistration]=useState(''),[model,setModel]=useState(''),[confirmed,setConfirmed]=useState(false);
  useEffect(()=>{
    let active=true;
    listBusinessVehicles().then(rows=>{if(active)setVehicles(rows);}).catch(()=>{if(active)setError('Fordonen kunde inte hämtas. Öppna menyn igen.');})
      .finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[]);
  const valid=/^[A-Z]{3}[0-9]{2}[0-9A-Z]$/.test(registration.replace(/ /g,'').toUpperCase());
  async function save(){
    if(busy||!confirmed||!valid)return;
    setBusy(true);setError('');
    try{
      const vehicle=await createBusinessVehicle(registration,model);
      setVehicles(old=>[...old,vehicle]);setForm(false);setRegistration('');setModel('');setConfirmed(false);
    }catch(e){setError(e instanceof Error?e.message:'Fordonet kunde inte sparas.');}
    finally{setBusy(false);}
  }
  return <section className="taxora-loan-register">
    <p>Fordon kan registreras från låneavier eller läggas till manuellt. Registret visar identifierade fordon, inte äganderätt eller bokfört värde.</p>
    {loading&&<p role="status">Hämtar fordon …</p>}
    {error&&<p role="alert" className="taxora-loan-error">{error}</p>}
    {!loading&&!vehicles.length&&<p>Inga fordon registrerade.</p>}
    {vehicles.map(v=><article key={v.id} className="taxora-loan-row"><strong>{v.registration}</strong><small>{v.model||'Modell ej angiven'}</small></article>)}
    {!form?<button className="taxora-doc-primary" type="button" disabled={loading||busy} onClick={()=>setForm(true)}>＋ Lägg till fordon</button>:
    <form className="taxora-expense-panel" onSubmit={e=>{e.preventDefault();void save();}}>
      <strong>Nytt fordon</strong>
      <label>Registreringsnummer<input type="text" required maxLength={10} value={registration} disabled={busy} onChange={e=>{setRegistration(e.target.value.toUpperCase());setConfirmed(false);}}/></label>
      <label>Modell (frivilligt)<input type="text" maxLength={60} value={model} disabled={busy} onChange={e=>{setModel(e.target.value);setConfirmed(false);}}/></label>
      <label className="taxora-expense-confirm"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/>Jag bekräftar att fordonet används i företaget.</label>
      <div className="taxora-loan-actions"><button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setForm(false);setConfirmed(false);}}>Avbryt</button><button type="submit" className="taxora-doc-primary" disabled={busy||!confirmed||!valid}>{busy?'Sparar …':'Spara fordon'}</button></div>
    </form>}
  </section>;
}
