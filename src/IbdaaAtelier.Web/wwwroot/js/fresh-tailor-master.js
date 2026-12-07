(() => {
 const daily=document.querySelector('input[name=daily]'),hours=document.getElementById('daily-hours'),picker=document.getElementById('leave-picker'),leave=document.querySelector('textarea[name=leave]');
 if(daily&&hours){const refresh=()=>{hours.textContent=(daily.value?(Number(daily.value)/60).toFixed(2):'—')+' '+hours.dataset.label;};daily.addEventListener('input',refresh);refresh();}
 document.querySelectorAll('[data-piece-preview]').forEach(x=>{const input=x.parentElement.querySelector('input[name=minutes]');const refresh=()=>{const n=Number(input.value),d=Number(x.dataset.daily);x.textContent=n>0&&d>0?Math.floor(d/n)+' '+x.dataset.pcs:x.dataset.fallback;};input.addEventListener('input',refresh);refresh();});
 if(picker&&leave)document.getElementById('add-leave').addEventListener('click',()=>{if(!picker.value)return;const values=leave.value.split(/\r?\n/).map(x=>x.trim()).filter(Boolean);if(!values.includes(picker.value)&&values.length<180){values.push(picker.value);leave.value=values.sort().join('\n');}picker.value='';});
})();
