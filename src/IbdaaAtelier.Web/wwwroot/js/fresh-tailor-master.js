(() => {
 const picker=document.getElementById('leave-picker'),leave=document.querySelector('textarea[name=leave]');
 if(picker&&leave)document.getElementById('add-leave').addEventListener('click',()=>{if(!picker.value)return;const values=leave.value.split(/\r?\n/).map(x=>x.trim()).filter(Boolean);if(!values.includes(picker.value)&&values.length<180){values.push(picker.value);leave.value=values.sort().join('\n');}picker.value='';});
})();
