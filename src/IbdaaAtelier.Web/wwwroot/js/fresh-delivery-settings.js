(() => {
 const count=document.getElementById('working-day-count'), holidays=document.getElementById('holidays'), picker=document.getElementById('holiday-picker'), add=document.getElementById('add-holiday');
 if(!count||!holidays||!picker||!add)return;
 const status=document.getElementById('holiday-status'),ar=document.documentElement.lang.startsWith('ar'),t=(en,arabic)=>ar?arabic:en;
 if(!status)return;
 picker.addEventListener('input',()=>status.textContent='');
 const days=Array.from(document.querySelectorAll('input[name="workingDays"]'));
 const refresh=()=>{count.textContent=days.filter(x=>x.checked).length+' '+count.dataset.label;};
 days.forEach(x=>x.addEventListener('change',refresh));refresh();
 add.addEventListener('click',()=>{
  if(!picker.value){status.textContent=t('Select a holiday date first.','اختر تاريخ العطلة أولاً.');picker.focus();return;}
  const list=holidays.value.split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
  if(list.includes(picker.value)){status.textContent=t('This holiday is already listed.','تاريخ العطلة مدرج بالفعل.');return;}
  if(list.length>=180){status.textContent=t('Maximum 180 holidays. Remove an old date first.','الحد الأقصى ١٨٠ عطلة. احذف تاريخاً قديماً أولاً.');return;}
  list.push(picker.value);holidays.value=list.sort().join('\n');picker.value='';picker.dispatchEvent(new Event('input',{bubbles:true}));
  status.textContent=t('Date added. Save calendar to apply.','تمت إضافة التاريخ. احفظ التقويم للتطبيق.');
 });
})();
