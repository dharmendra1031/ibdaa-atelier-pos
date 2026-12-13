(() => {
 const host=document.querySelector("[data-opening-stock]");if(!host)return;
 const item=host.querySelector("#opening-item"),quantity=host.querySelector("#opening-quantity"),save=host.querySelector("[data-opening-save]");
 function update(){
  const option=item.selectedOptions[0],product=item.value.startsWith("p:")?item.value.slice(2):"";
  for(const key of ["size","colour"]){
   const field=host.querySelector("[data-opening-"+key+"]"),select=host.querySelector("#opening-"+key);
   let count=0;for(const opt of select.options){if(!opt.value)continue;const match=!!product&&opt.dataset.product===product;opt.hidden=!match;opt.disabled=!match;if(match)count++;}
   select.value="";field.hidden=count===0;select.disabled=count===0;select.required=count>0;
   if(count===1)select.value=Array.from(select.options).find(o=>o.value&&!o.disabled).value;
  }
  const step=String(10**(-Number(option?.dataset.decimals??3)));quantity.step=step;quantity.min=step;
  host.querySelector("[data-opening-unit]").textContent=option?.dataset.unit??"";
 }
 item.addEventListener("change",update);update();
 host.querySelector("[data-opening-form]").addEventListener("submit",()=>{save.disabled=true;});
})();
