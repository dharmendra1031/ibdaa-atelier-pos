(() => {
 const form=document.querySelector("[data-supplier-payment]");if(!form)return;
 const method=form.querySelector("#supplier-method"),ref=form.querySelector("#supplier-reference");
 const update=()=>{ref.required=method.value==="5";};
 method.addEventListener("change",update);update();
 form.addEventListener("submit",()=>{form.querySelector("button[type=submit]").disabled=true;});
})();
