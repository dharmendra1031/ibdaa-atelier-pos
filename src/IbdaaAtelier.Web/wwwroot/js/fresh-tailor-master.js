(() => {
 const picker=document.getElementById('leave-picker'),leave=document.querySelector('textarea[name=leave]'),add=document.getElementById('add-leave'),status=document.getElementById('leave-status');
 if(!picker||!leave||!add||!status)return;
 const ar=document.documentElement.lang.startsWith('ar'),t=(en,arabic)=>ar?arabic:en;
 picker.addEventListener('input',()=>status.textContent='');
 add.addEventListener('click',()=>{
  if(!picker.value){status.textContent=t('Select a leave date first.','اختر تاريخ الإجازة أولاً.');picker.focus();return;}
  const values=leave.value.split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
  if(values.includes(picker.value)){status.textContent=t('This leave date is already listed.','تاريخ الإجازة مدرج بالفعل.');return;}
  if(values.length>=180){status.textContent=t('Maximum 180 leave dates. Remove an old date first.','الحد الأقصى ١٨٠ تاريخ إجازة. احذف تاريخاً قديماً أولاً.');return;}
  values.push(picker.value);leave.value=values.sort().join('\n');picker.value='';picker.dispatchEvent(new Event('input',{bubbles:true}));
  status.textContent=t('Date added. Save tailor configuration to apply.','تمت إضافة التاريخ. احفظ إعدادات الخياط للتطبيق.');
 });
})();
