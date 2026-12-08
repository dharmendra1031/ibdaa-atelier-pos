(() => {
 const product=document.querySelector('[data-product-form]');
 if(product){
 const type=product.querySelector('#ProductType'),group=product.querySelector('[data-production-duration]'),duration=product.querySelector('#EstimatedMinutes');
 const category=product.querySelector('#CategoryId');
 const refresh=()=>{
   if(category){
     const categoryType=category.selectedOptions[0]?.dataset.categoryType;
     for(const option of type.options){option.disabled=categoryType==='2'?option.value!=='3':option.value==='3';option.hidden=option.disabled;}
     if(type.selectedOptions[0]?.disabled)type.value=[...type.options].find(o=>!o.disabled)?.value||'';
   }
   const ready=type.value==='1';group.hidden=ready;duration.disabled=ready;if(ready)duration.value='';
   duration.required=!ready&&(product.querySelector('#Active')?.checked??false);
   const measurements=product.querySelector('[data-inline-measurements]');
   measurements.hidden=ready;measurements.querySelectorAll('input,select,button').forEach(x=>x.disabled=ready);
   const options=product.querySelector('[data-inline-options]');options.hidden=type.value==='3';options.querySelectorAll('input,select,button').forEach(x=>x.disabled=options.hidden);
 };
 const reindex=(container)=>[...container.querySelectorAll('[data-config-row]')].forEach((row,n)=>row.querySelectorAll('[name]').forEach(x=>x.name=x.name.replace(/\[\d+\]/,'['+n+']')));
 product.addEventListener('click',e=>{
    const add=e.target.closest('[data-add-row]'),remove=e.target.closest('[data-remove-row]');
    if(add){const kind=add.dataset.addRow,container=product.querySelector('[data-rows="'+kind+'"]');if(container.children.length>=200)return;container.append(product.querySelector('[data-template="'+kind+'"]').content.cloneNode(true));reindex(container);}
    if(remove){const row=remove.closest('[data-config-row]'),container=row.parentElement;row.remove();reindex(container);}
 });
 category?.addEventListener('change',refresh);type.addEventListener('change',refresh);product.querySelector('#Active')?.addEventListener('change',refresh);refresh();
 }
 const measure=document.querySelector('[data-measurement-create]');
 if(measure){
 const type=measure.querySelector('#InputType'),unit=measure.querySelector('#Unit'),choices=measure.querySelector('#Choices'),min=measure.querySelector('#MinValue'),max=measure.querySelector('#MaxValue');
 const refresh=()=>{const numeric=type.value==='1',selection=type.value==='3';
 measure.querySelectorAll('[data-numeric-field]').forEach(x=>x.hidden=!numeric);
 measure.querySelector('[data-selection-field]').hidden=!selection;
 unit.required=numeric;choices.required=selection;
 if(numeric){if(!unit.value)unit.value='cm';}else{unit.value='';min.value='';max.value='';}
 min.disabled=max.disabled=!numeric;
 if(!selection)choices.value='';choices.disabled=!selection;
 };
 type.addEventListener('change',refresh);refresh();
 }
 const option=document.querySelector('[data-option-create]');
 if(option){
 const type=option.querySelector('#OptionType'),hex=option.querySelector('#HexCode'),picker=option.querySelector('#colour-picker'),group=option.querySelector('[data-colour-field]');
 const refresh=()=>{const colour=type.value==='2';group.hidden=!colour;hex.disabled=!colour;picker.disabled=!colour;if(!colour)hex.value='';else if(/^#[0-9a-f]{6}$/i.test(hex.value))picker.value=hex.value;};
 picker.addEventListener('input',()=>hex.value=picker.value.toUpperCase());
 hex.addEventListener('input',()=>{if(/^#[0-9a-f]{6}$/i.test(hex.value))picker.value=hex.value;});
 type.addEventListener('change',refresh);refresh();
 }
})();