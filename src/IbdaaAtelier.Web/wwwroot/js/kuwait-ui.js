(() => {
    "use strict";
    const ar=document.documentElement.lang.startsWith("ar"), t=(en,arabic)=>ar?arabic:en;
    const digits=v=>v.replace(/[٠-٩۰-۹]/g,x=>String(x.charCodeAt(0)-(x.charCodeAt(0)>=1776?1776:1632)));
    const showDate=v=>/^\d{4}-\d{2}-\d{2}$/.test(v||"")?v.split("-").reverse().join("-"):"";
    const canonical=v=>{
        if(!/^\d{2}-\d{2}-\d{4}$/.test(v))return "";
        const iso=v.split("-").reverse().join("-"), d=new Date(iso+"T00:00:00Z");
        return Number.isFinite(d.getTime())&&d.toISOString().slice(0,10)===iso&&iso.slice(0,4)!=="0000"?iso:"";
    };
    const dateFields=new Map();
    function decorateDate(native){
        if(dateFields.has(native)||native.closest("[data-native-date]"))return;
        const wrapper=document.createElement("span");
        wrapper.className="kuwait-date-control";
        const label=native.labels?.[0];
        const input=document.createElement("input");
        input.type="text";input.className="form-control kuwait-date-text";input.inputMode="numeric";
        input.placeholder="dd-MM-yyyy";input.maxLength=10;input.dir="ltr";input.autocomplete="off";
        input.setAttribute("aria-label",native.getAttribute("aria-label")||label?.textContent.trim()||t("Date (dd-MM-yyyy)","التاريخ (يوم-شهر-سنة)"));
        if(native.id){input.id=native.id+"-display";if(label?.htmlFor===native.id)label.htmlFor=input.id;}
        native.before(wrapper);wrapper.append(input,native);native.classList.add("kuwait-native-picker");native.tabIndex=-1;
        native._kuwaitDateText=input;
        let fromDisplay=false;
        function sync(){
            if(fromDisplay)return;
            input.value=showDate(native.value);input.disabled=native.disabled;input.readOnly=native.readOnly;input.required=native.required;
            input.setCustomValidity("");
        }
        function validate(){
            const raw=input.value, iso=canonical(raw);
            native.value=iso;
            const bad=raw!==""&&(!iso||!native.validity.valid);
            input.setCustomValidity(bad?t("Enter a valid date in dd-MM-yyyy format within the allowed range.","أدخل تاريخاً صالحاً بالصيغة يوم-شهر-سنة ضمن النطاق المسموح."):"");
        }
        input.addEventListener("input",()=>{
            input.value=digits(input.value).replace(/[^0-9-]/g,"").slice(0,10);
            validate();
            if(native.value||!input.value){fromDisplay=true;try{native.dispatchEvent(new Event("input",{bubbles:true}));}finally{fromDisplay=false;}}
        });
        input.addEventListener("change",()=>{
            validate();
            if(input.validity.valid){fromDisplay=true;try{native.dispatchEvent(new Event("change",{bubbles:true}));}finally{fromDisplay=false;}}
        });
        native.addEventListener("input",sync);
        native.addEventListener("change",sync);
        native.addEventListener("invalid",()=>{if(input.isConnected)input.focus();});
        // Input/change from the display field must not reset an incomplete edit.
        dateFields.set(native,{input,sync});
        sync();
    }
    function scan(root){
        if(root instanceof HTMLInputElement&&root.type==="date")decorateDate(root);
        root.querySelectorAll?.('input[type="date"]').forEach(decorateDate);
    }
    scan(document);
    // Reconcile programmatic changes (reset, calendar add, dialog open) without
    // changing the canonical input name, ISO value, or the existing POST contract.
    function syncDates(){
        for(const [native,state] of dateFields){
            if(!native.isConnected){dateFields.delete(native);continue;}
            if(document.activeElement!==state.input&&!state.input.validity.customError)state.sync();
            state.input.disabled=native.disabled;state.input.readOnly=native.readOnly;state.input.required=native.required;
        }
    }
    document.addEventListener("reset",e=>queueMicrotask(()=>{for(const [native,state] of dateFields)if(native.form===e.target)state.sync();}));
    document.addEventListener("click",()=>queueMicrotask(syncDates));
    const observer=new MutationObserver(records=>{
        for(const r of records){
            if(r.type==="childList"){for(const n of r.addedNodes)if(n instanceof Element)scan(n);}
            else if(r.type==="attributes"&&r.attributeName==="open")syncDates();
        }
    });
    observer.observe(document.body,{childList:true,subtree:true,attributes:true,attributeFilter:["open"]});
    // Filter keystrokes rather than silently truncating or rounding financial data.
    const numeric=e=>e instanceof HTMLInputElement&&e.type==="number";
    const phone=e=>e instanceof HTMLInputElement&&e.type==="tel";
    function allowed(el,fragment){
        if(numeric(el)){
            const step=Number(el.step||"1"), integer=el.step!=="any"&&Number.isInteger(step);
            const negative=el.min===""||Number(el.min)<0;
            return !(integer?negative?/[^0-9-]/:/[^0-9]/:negative?/[^0-9.\-]/:/[^0-9.]/).test(fragment);
        }
        if(phone(el))return /^[0-9+() -]*$/.test(digits(fragment));
        return true;
    }
    document.addEventListener("beforeinput",e=>{
        if(e.isComposing||typeof e.data!=="string"||!e.inputType.startsWith("insert"))return;
        if(!allowed(e.target,e.data))e.preventDefault();
    });
    document.addEventListener("paste",e=>{
        const field=e.target;if(!numeric(field)&&!phone(field))return;
        if(!allowed(field,e.clipboardData?.getData("text")||""))e.preventDefault();
    });
    document.addEventListener("focusout",e=>{
        const field=e.target;
        if(numeric(field)&&Number(field.step)===0.001&&field.value!==""&&field.validity.valid&&Number.isFinite(field.valueAsNumber)){
            field.value=field.valueAsNumber.toFixed(3);
        }
    });
    const visible=el=>!el.disabled&&!el.readOnly&&el.tabIndex>=0&&!el.closest("[hidden]")&&el.getClientRects().length>0&&getComputedStyle(el).visibility!=="hidden";
    // Respect POS search and other feature handlers that already own Enter.
    // Textareas retain newline; explicit buttons retain native activation.
    document.addEventListener("keydown",e=>{
        if(e.defaultPrevented||e.isComposing||e.key!=="Enter"||e.ctrlKey||e.altKey||e.metaKey||e.shiftKey)return;
        const el=e.target;
        if(!(el instanceof HTMLInputElement)||["hidden","button","submit","reset","checkbox","radio","file","search"].includes(el.type)||el.readOnly||el.closest("[data-enter-native]"))return;
        const scope=el.closest("dialog[open]")||el.form||el.closest("#item-fields");
        if(!scope)return;
        const fields=[...scope.querySelectorAll("input,select,textarea,button[type=submit]")].filter(x=>visible(x)&&!["hidden","checkbox","radio","file","button","reset"].includes(x.type));
        const i=fields.indexOf(el);
        if(i<0||i===fields.length-1)return;
        e.preventDefault();
        if(el.reportValidity())fields[i+1].focus();
    });
    // Preserve opener only when feature code did not already choose a valid
    // next focus target. Native dialogs remain in charge of their normal focus.
    const openers=new WeakMap();let lastPointer=null;
    document.addEventListener("pointerdown",e=>{lastPointer=e.target.closest?.("button,a,input")||null;},true);
    document.addEventListener("focusin",e=>{
        const dialog=e.target.closest?.("dialog[open]");
        if(dialog&&!openers.has(dialog)&&lastPointer&&!dialog.contains(lastPointer))openers.set(dialog,lastPointer);
    });
    document.addEventListener("close",e=>{
        const dialog=e.target;if(!(dialog instanceof HTMLDialogElement))return;
        const opener=openers.get(dialog);openers.delete(dialog);
        queueMicrotask(()=>{if((document.activeElement===document.body||dialog.contains(document.activeElement))&&opener&&visible(opener))opener.focus();});
    },true);
})();
