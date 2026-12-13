(() => {
 const form=document.querySelector("[data-material-usage]");if(!form)return;
 const movement=form.querySelector("#usage-movement"),source=form.querySelector("#usage-source"),issue=form.querySelector("#usage-issue"),quantity=form.querySelector("#usage-quantity"),notes=form.querySelector("#usage-notes");
 function update(){
  const taking=movement.value==="1",chosen=taking?source:issue;
  source.disabled=!taking;source.required=taking;issue.disabled=taking;issue.required=!taking;
  form.querySelector("[data-source-field]").hidden=!taking;form.querySelector("[data-issue-field]").hidden=taking;
  const option=chosen.selectedOptions[0],step=String(10**(-Number(option?.dataset.places??3)));
  quantity.step=step;quantity.min=step;quantity.max=option?.dataset.available??"";notes.required=movement.value==="3";
 }
 movement.addEventListener("change",()=>{quantity.value="";update();});source.addEventListener("change",update);issue.addEventListener("change",update);update();
 form.addEventListener("submit",()=>{form.querySelector("[data-save-usage]").disabled=true;});
})();
