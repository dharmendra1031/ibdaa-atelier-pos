(() => {
    "use strict";
    const dialog=document.getElementById("urgent-order-dialog"), form=document.getElementById("urgent-order-form");
    if(!dialog||!form)return;
    const ar=document.documentElement.lang==="ar", t=(en,arabic)=>ar?arabic:en;
    const status=document.getElementById("urgent-result"), cancel=document.getElementById("urgent-cancel");
    const submit=form.querySelector('button[type="submit"]');
    let selected=null,busy=false;
    const dateText=v=>typeof v==="string"&&/^\d{4}-\d{2}-\d{2}$/.test(v)?v.split("-").reverse().join("-"):v;
    function message(value,error=false){status.textContent=value;status.classList.toggle("text-danger",error);}
    function clearPassword(){form.elements.password.value="";}
    document.querySelectorAll("[data-urgent-open]").forEach(button=>button.addEventListener("click",()=>{
        if(busy)return;
        selected=button;form.reset();message("");
        form.elements.id.value=button.dataset.orderId;
        form.elements.expected.value=button.dataset.version;
        form.elements.oldDue.value=button.dataset.current;
        document.getElementById("urgent-current").value=dateText(button.dataset.current);
        document.getElementById("urgent-invoice").textContent=button.dataset.invoice;
        const date=new Date(button.dataset.current+"T00:00:00Z");
        date.setUTCDate(date.getUTCDate()-1);
        form.elements.due.max=date.toISOString().slice(0,10);
        dialog.showModal();(form.elements.due._kuwaitDateText||form.elements.due).focus();
    }));
    cancel.addEventListener("click",()=>{if(!busy){clearPassword();dialog.close();}});
    dialog.addEventListener("cancel",event=>{if(busy)event.preventDefault();else clearPassword();});
    dialog.addEventListener("close",()=>{clearPassword();selected?.focus();});
    form.addEventListener("submit",async event=>{
        event.preventDefault();if(busy||!selected)return;
        busy=true;submit.disabled=true;cancel.disabled=true;
        message(t("Saving…","جار الحفظ…"));
        const payload=new FormData(form);clearPassword();
        try{
            const response=await fetch(form.action,{method:"POST",body:payload,credentials:"same-origin",headers:{"X-Atelier-Form":"1"}});
            if(response.redirected){message(t("Sign in again and review the order.","سجل الدخول مجدداً وراجع الطلب."),true);return;}
            if(!response.ok){
                message(response.status===403?t("Authentication failed or permission denied.","فشل التحقق أو لا توجد صلاحية."):response.status===409||response.status===404?t("Order changed or production assignment is incomplete. Reload and review.","تغير الطلب أو لم يكتمل تعيين الإنتاج. أعد التحميل وراجع الطلب."):response.status===400?t("Choose an earlier future working day and enter a reason.","اختر يوم عمل مستقبلياً أبكر وأدخل السبب."):t("Unable to confirm the change. Review the order before retrying.","تعذر تأكيد التغيير. راجع الطلب قبل المحاولة مجدداً."),true);
                return;
            }
            const result=await response.json();
            if(result.saved!==true||!/^\d{4}-\d{2}-\d{2}$/.test(result.due)||! /^[0-9A-Fa-f]{16}$/.test(result.version))throw Error("Unexpected result");
            const row=selected.closest("tr");row.querySelector("[data-order-due]").textContent=dateText(result.due);
            row.querySelector("[data-order-urgent]").hidden=false;
            selected.dataset.current=result.due;selected.dataset.version=result.version;
            dialog.close();
        }catch{message(t("Result could not be confirmed. Reload and review before retrying.","تعذر تأكيد النتيجة. أعد التحميل وراجع الطلب قبل المحاولة مجدداً."),true);}
        finally{clearPassword();busy=false;submit.disabled=false;cancel.disabled=false;}
    });
})();

(() => {
    const dialog=document.getElementById("cancel-order-dialog"),form=document.getElementById("cancel-order-form");
    if(!dialog||!form)return;
    document.querySelectorAll("[data-cancel-open]").forEach(button=>button.addEventListener("click",()=>{
        form.reset();form.querySelector("[data-form-feedback]")?.remove();
        form.elements.id.value=button.dataset.orderId;
        form.elements.expected.value=button.dataset.version;
        document.getElementById("cancel-invoice").textContent=button.dataset.invoice;
        dialog.showModal();form.elements.reason.focus();
    }));
    const busy=()=>form.querySelector('button[type="submit"]').disabled;
    document.getElementById("cancel-order-back").onclick=()=>{if(!busy())dialog.close();};
    dialog.addEventListener("cancel",e=>{if(busy())e.preventDefault();});
})();
