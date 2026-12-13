(() => {
    "use strict";
    const ar=document.documentElement.lang==="ar";
    const editor=document.querySelector("[data-supplier-edit]");
    if(editor){
        const country=editor.querySelector("#CountryCode"),currency=editor.querySelector("#DefaultCurrency"),mobile=editor.querySelector("#Mobile"),hint=editor.querySelector("#supplier-mobile-hint");
        let currencyChosen=editor.dataset.existing==="true";
        currency.addEventListener("change",()=>{currencyChosen=true;});
        function suggest(changed){
            const option=country.selectedOptions[0];
            if(!option)return;
            if(changed&&!currencyChosen)currency.value=option.dataset.currency;
            mobile.placeholder=option.dataset.prefix;
            hint.textContent=ar?("الرمز المقترح "+option.dataset.prefix+" · يمكنك إدخال رقم دولي آخر"):("Suggested code "+option.dataset.prefix+" · local or international number");
        }
        country.addEventListener("change",()=>suggest(true));suggest(false);
    }
    document.querySelectorAll("[data-supplier-status-form]").forEach(form=>{
        form.addEventListener("submit",event=>{
            if(!window.confirm(form.dataset.confirmMessage)){event.preventDefault();return;}
            form.elements.confirmed.value="true";
        });
    });
})();
