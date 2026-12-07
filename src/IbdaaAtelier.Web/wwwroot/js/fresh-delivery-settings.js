(() => {
 const count=document.getElementById('working-day-count'), holidays=document.getElementById('holidays'), picker=document.getElementById('holiday-picker'), add=document.getElementById('add-holiday');
 if(!count||!holidays||!picker||!add)return;
 const days=Array.from(document.querySelectorAll('input[name="workingDays"]'));
 const refresh=()=>{count.textContent=days.filter(x=>x.checked).length+' '+count.dataset.label;};
 days.forEach(x=>x.addEventListener('change',refresh));refresh();
 add.addEventListener('click',()=>{
  if(!picker.value)return;
  const list=holidays.value.split(/\r?\n/).map(x=>x.trim()).filter(Boolean);
  if(!list.includes(picker.value)&&list.length<180){list.push(picker.value);holidays.value=list.sort().join('\n');}
  picker.value='';
 });
})();
