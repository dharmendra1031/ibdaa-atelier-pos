(() => {
 const ar=document.documentElement.lang.startsWith('ar'),t=(en,arabic)=>ar?arabic:en;
 for(const group of document.querySelectorAll('[data-select-group]')){
  const toggle=group.querySelector('[data-select-all]'),items=[...group.querySelectorAll('input[data-select-item="true"]:not(:disabled)')];
  if(!toggle)continue;
  const refresh=()=>{const n=items.filter(x=>x.checked).length;toggle.disabled=items.length===0;toggle.checked=items.length>0&&n===items.length;toggle.indeterminate=n>0&&n<items.length;};
  toggle.addEventListener('change',()=>{const checked=toggle.checked;for(const item of items){item.checked=checked;item.dispatchEvent(new Event('change',{bubbles:true}));}refresh();});
  for(const item of items)item.addEventListener('change',refresh);
  refresh();
 }
 const count=document.getElementById('working-day-count');
 if(count){
  const days=Array.from(document.querySelectorAll('input[name="workingDays"]'));
  const refresh=()=>{count.textContent=days.filter(x=>x.checked).length+' '+count.dataset.label;};
  days.forEach(x=>x.addEventListener('change',refresh));refresh();
 }
 for(const kind of ['holiday','leave']){
  const holiday=kind==='holiday',picker=document.getElementById(kind+'-picker'),add=document.getElementById('add-'+kind),status=document.getElementById(kind+'-status'),list=document.getElementById(kind+'-list'),raw=document.getElementById(kind+'-raw'),value=holiday?document.getElementById('holidays'):document.querySelector('textarea[name="leave"]');
  if(!picker||!add||!status||!list||!raw||!value)continue;
  const dates=()=>value.value.split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
  const saved=()=>status.textContent=holiday?t('Date added. Save calendar to apply.','تمت إضافة التاريخ. احفظ التقويم للتطبيق.'):t('Date added. Save tailor configuration to apply.','تمت إضافة التاريخ. احفظ إعدادات الخياط للتطبيق.');
  const render=()=>{
   list.replaceChildren();
   const values=dates();
   if(!values.length){const empty=document.createElement('p');empty.className='small text-secondary';empty.textContent=holiday?t('No holidays configured.','لا توجد عطلات محددة.'):t('No leave dates configured.','لا توجد إجازات محددة.');list.append(empty);}
   for(const date of values){
    const row=document.createElement('div');row.className='d-flex align-items-center gap-2 mb-1';row.dataset.configuredDate=date;
    const text=document.createElement('span');text.dir='ltr';text.textContent=/^\d{4}-\d{2}-\d{2}$/.test(date)?date.split('-').reverse().join('-'):date;
    const remove=document.createElement('button');remove.type='button';remove.className='btn btn-sm btn-outline-danger';remove.textContent=t('Remove','حذف');remove.setAttribute('aria-label',t('Remove ','حذف ')+text.textContent);
    remove.onclick=()=>{value.value=dates().filter(x=>x!==date).join('\n');render();status.textContent=holiday?t('Date removed. Save calendar to apply.','تم حذف التاريخ. احفظ التقويم للتطبيق.'):t('Date removed. Save tailor configuration to apply.','تم حذف التاريخ. احفظ إعدادات الخياط للتطبيق.');picker.focus();};
    row.append(text,remove);list.append(row);
   }
  };
  // Keep the existing form payload and non-JavaScript editing fallback.
  raw.classList.remove('d-block');raw.hidden=true;value.hidden=true;render();
  picker.addEventListener('input',()=>status.textContent='');
  add.addEventListener('click',()=>{
   if(!picker.value){status.textContent=holiday?t('Select a holiday date first.','اختر تاريخ العطلة أولاً.'):t('Select a leave date first.','اختر تاريخ الإجازة أولاً.');picker.focus();return;}
   const values=dates();
   if(values.includes(picker.value)){status.textContent=holiday?t('This holiday is already listed.','تاريخ العطلة مدرج بالفعل.'):t('This leave date is already listed.','تاريخ الإجازة مدرج بالفعل.');return;}
   if(values.length>=180){status.textContent=holiday?t('Maximum 180 holidays. Remove an old date first.','الحد الأقصى ١٨٠ عطلة. احذف تاريخاً قديماً أولاً.'):t('Maximum 180 leave dates. Remove an old date first.','الحد الأقصى ١٨٠ تاريخ إجازة. احذف تاريخاً قديماً أولاً.');return;}
   values.push(picker.value);value.value=values.sort().join('\n');picker.value='';picker.dispatchEvent(new Event('input',{bubbles:true}));render();saved();
  });
 }
})();
