(() => {
 const groups=new Map();
 for(const input of document.querySelectorAll('[data-filter-rows]')){
  const selector=input.dataset.filterRows;
  if(!groups.has(selector))groups.set(selector,[]);
  groups.get(selector).push(input);
 }
 for(const [selector,inputs] of groups){
  const rows=Array.from(document.querySelectorAll(selector));
  const empty=Array.from(document.querySelectorAll('[data-filter-empty]')).find(x=>x.dataset.filterEmpty===selector);
  const filter=()=>{for(const row of rows)row.hidden=!inputs.every(input=>{
   const value=input.value.trim();
   if(!value)return true;
   const attribute=input.dataset.filterAttribute;
   return attribute?row.getAttribute(attribute)===value:row.textContent.toLocaleLowerCase().includes(value.toLocaleLowerCase());
  });if(empty)empty.hidden=rows.some(row=>!row.hidden);};
  for(const input of inputs)input.addEventListener('input',filter);
  filter();
 }
})();
