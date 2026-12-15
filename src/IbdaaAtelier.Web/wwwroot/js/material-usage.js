(() => {
 const form=document.querySelector("[data-material-usage]");if(!form)return;
 const movement=form.querySelector("#usage-movement"),source=form.querySelector("#usage-source"),issue=form.querySelector("#usage-issue"),quantity=form.querySelector("#usage-quantity"),notes=form.querySelector("#usage-notes");
 const ar=document.documentElement.lang.startsWith("ar"),t=(en,arabic)=>ar?arabic:en;
 const actions=form.querySelector("[data-usage-actions]"),guidance=form.querySelector("[data-usage-guidance]"),unit=form.querySelector("[data-usage-unit]"),available=form.querySelector("#usage-available"),notesLabel=form.querySelector("[data-usage-notes-label]");
 const choices={
  "1":{icon:"↓",name:t("Take","أخذ"),hint:t("Take material from shop stock.","خذ المادة من مخزون المتجر.")},
  "2":{icon:"↶",name:t("Return","إرجاع"),hint:t("Return unused material to stock.","أعد المادة غير المستخدمة إلى المخزون.")},
  "3":{icon:"✂",name:t("Waste","هدر"),hint:t("Record wasted material already taken. Stock is not deducted again.","سجل هدر المادة المأخوذة سابقاً. لن تخصم من المخزون مرة أخرى.")}
 };
 for(const option of movement.options){
  const choice=choices[option.value];if(!choice)continue;
  const button=document.createElement("button");button.type="button";button.className="btn btn-outline-secondary fresh-usage-action";button.dataset.usageAction=option.value;
  const icon=document.createElement("span");icon.setAttribute("aria-hidden","true");icon.className="fresh-usage-action-icon";icon.textContent=choice.icon;
  const label=document.createElement("strong");label.textContent=choice.name;button.append(icon,label);
  button.addEventListener("click",()=>{if(movement.value!==option.value){movement.value=option.value;movement.dispatchEvent(new Event("change"));}});
  actions.append(button);
 }
 function update(){
  const taking=movement.value==="1",chosen=taking?source:issue;
  source.disabled=!taking;source.required=taking;issue.disabled=taking;issue.required=!taking;
  form.querySelector("[data-source-field]").hidden=!taking;form.querySelector("[data-issue-field]").hidden=taking;
  const option=chosen.selectedOptions[0],step=String(10**(-Number(option?.dataset.places??3)));
  quantity.step=step;quantity.min=step;quantity.max=option?.dataset.available??"";quantity.inputMode=step==="1"?"numeric":"decimal";notes.required=movement.value==="3";
  for(const button of actions.querySelectorAll("[data-usage-action]")){
   const selected=button.dataset.usageAction===movement.value;
   button.setAttribute("aria-pressed",String(selected));button.classList.toggle("btn-primary",selected);button.classList.toggle("btn-outline-secondary",!selected);
  }
  guidance.textContent=choices[movement.value]?.hint??"";
  unit.textContent=option?.dataset.unit??"";
  available.textContent=option?.dataset.available!==undefined?
   (taking?t("Available in this stock piece: ","المتاح في قطعة المخزون: "):t("Remaining from this issue: ","المتبقي من الصرف: "))+option.dataset.available+" "+(option.dataset.unit??""):
   (taking?t("Choose the correct stock piece first.","اختر قطعة المخزون الصحيحة أولاً."):t("Choose the material you took earlier.","اختر المادة التي أخذتها سابقاً."));
  notesLabel.textContent=movement.value==="3"?t("Waste reason (required)","سبب الهدر (مطلوب)"):t("Notes (optional)","ملاحظات (اختياري)");
 }
 movement.addEventListener("change",()=>{quantity.value="";update();});
 for(const select of [source,issue])select.addEventListener("change",()=>{quantity.value="";update();});
 update();actions.hidden=false;form.querySelector("[data-usage-fallback]").hidden=true;
 form.addEventListener("submit",()=>{form.querySelector("[data-save-usage]").disabled=true;});
})();
