(() => {
 const form=document.querySelector('form[data-purchase="receive"]'), output=document.getElementById('purchase-preview');
 if(!form||!output)return;
 const fields=['PurchaseAmount','AgentFee','Shipping','Transport','OtherExpense'];
 function update(){
  let total=0n;
  for(const row of form.querySelectorAll('.fresh-purchase-lines tbody tr')){
   if(!row.querySelector('select')?.value)continue;
   for(const field of fields){
    const value=row.querySelector('input[name$=".'+field+'"]')?.value||'0';
    if(!/^\d+(\.\d{1,3})?$/.test(value)){output.textContent='—';return;}
    const [whole,fraction='']=value.split('.');total+=BigInt(whole)*1000n+BigInt(fraction.padEnd(3,'0'));
   }
  }
  output.textContent=String(total/1000n)+'.'+String(total%1000n).padStart(3,'0');
 }
 form.addEventListener('input',update);form.addEventListener('change',update);update();
})();