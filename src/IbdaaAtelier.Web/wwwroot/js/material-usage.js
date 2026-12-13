(() => {
 const form=document.querySelector("[data-material-usage]");if(!form)return;
 const source=form.querySelector("#usage-source"),taken=form.querySelector("#usage-taken"),returned=form.querySelector("#usage-returned"),wasted=form.querySelector("#usage-wasted"),notes=form.querySelector("#usage-notes");
 function update(){
  const option=source.selectedOptions[0],step=String(10**(-Number(option?.dataset.places??3)));
  for(const input of [taken,returned,wasted])input.step=step;
  taken.min=step;taken.max=option?.dataset.available??"";
  const t=Number(taken.value),r=Number(returned.value),w=Number(wasted.value),net=Math.round((t-r-w)*1000)/1000;
  returned.setCustomValidity("");wasted.setCustomValidity("");
  if(r>=t&&t>0)returned.setCustomValidity(document.documentElement.lang==="ar"?"المرتجع يجب أن يكون أقل من المأخوذ":"Returned quantity must be less than taken.");
  if(net<0)wasted.setCustomValidity(document.documentElement.lang==="ar"?"تحقق من الكميات":"Check quantities.");
  notes.required=w>0;form.querySelector("[data-usage-consumed]").textContent=String(Math.max(0,net));
 }
 form.addEventListener("input",update);source.addEventListener("change",update);update();
 form.addEventListener("submit",()=>{form.querySelector("button[type=submit]").disabled=true;});
})();
