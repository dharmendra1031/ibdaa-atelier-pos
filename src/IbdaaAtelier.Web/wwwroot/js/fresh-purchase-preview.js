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
 const add=document.getElementById('add-purchase-line');
 if(add){
  const rows=Array.from(form.querySelectorAll('.fresh-purchase-lines tbody tr'));
  let visible=Math.max(1,...rows.map((row,i)=>row.querySelector('select')?.value||Array.from(row.querySelectorAll('input')).some(x=>x.value!=='')?i+1:0));
  function showRows(){rows.forEach((row,i)=>row.hidden=i>=visible);add.hidden=visible>=50;}
  add.onclick=()=>{
   if(visible>=50)return;
   if(visible>=rows.length){
    const row=rows[0].cloneNode(true);
    for(const field of row.querySelectorAll('input,select')){
     field.name=field.name.replace(/lines\[\d+\]/,'lines['+rows.length+']');
     field.removeAttribute('value');
     if(field.tagName==='SELECT')for(const option of field.options)option.removeAttribute('selected');
     field.value='';
    }
    rows[0].parentElement.appendChild(row);rows.push(row);
   }
   visible++;showRows();rows[visible-1].querySelector('select')?.focus();
  };
  showRows();
 }
 form.addEventListener('input',update);form.addEventListener('change',update);update();
})();