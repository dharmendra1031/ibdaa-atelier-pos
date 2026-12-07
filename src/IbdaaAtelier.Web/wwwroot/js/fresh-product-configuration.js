(() => {
 const product=document.querySelector('[data-product-create]');
 if(product){
 const type=product.querySelector('#ProductType'),group=product.querySelector('[data-production-duration]'),duration=product.querySelector('#EstimatedMinutes');
 const refresh=()=>{const ready=type.value==='1';group.hidden=ready;if(ready)duration.value='';duration.disabled=ready;};
 type.addEventListener('change',refresh);refresh();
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