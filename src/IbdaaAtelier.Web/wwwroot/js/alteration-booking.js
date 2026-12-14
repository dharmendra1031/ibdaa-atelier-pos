(() => {
    "use strict";
    const form=document.querySelector("[data-alteration-booking]");
    if(!form)return;
    const ar=document.documentElement.lang==="ar",t=(en,arabic)=>ar?arabic:en;
    const options=JSON.parse(form.querySelector("[data-booking-options]").textContent);
    const approve=form.dataset.approvePrice==="true",select=form.querySelector("#alt-service");
    const add=form.querySelector("[data-add-service]"),list=form.querySelector("[data-booking-lines]"),save=form.querySelector("[data-save-draft]");
    const error=form.querySelector("[data-draft-error]"),total=form.querySelector("[data-draft-total]"),items=[];
    const element=(tag,css="",text="")=>{const node=document.createElement(tag);node.className=css;node.textContent=text;return node;};
    function field(parent,label,input,css="col-md-4"){
        const wrap=element("div",css),l=element("label","d-block");
        l.append(element("span","form-label",label),input);wrap.append(l);parent.append(wrap);
    }
    const input=(type,required=false)=>{const n=element("input","form-control");n.type=type;n.required=required;return n;};
    const numeric=(min,max,step,required)=>{const n=input("number",required);n.min=min;n.max=max;n.step=step;n.dir="ltr";return n;};
    const money=n=>Math.round(Number(n)*1000);
    function sync(){
        add.disabled=!select.value||items.length>=20;
        save.disabled=items.length===0;
        let sum=0;for(const x of items)sum+=money(x.price.value)*Number(x.qty.value);
        total.textContent=Number.isFinite(sum)?(sum/1000).toFixed(3)+" KWD":"—";
    }
    select.addEventListener("change",sync);
    add.addEventListener("click",()=>{
        const s=options.find(x=>x.id===Number(select.value));
        if(!s||items.length>=20||s.priceType===2&&!approve)return;
        const section=element("section","border rounded p-3 mb-3");section.dataset.bookingLine="";
        const heading=element("div","d-flex justify-content-between gap-2 mb-2");
        heading.append(element("h2","h5 mb-0",ar?s.nameAr:s.name));
        const remove=element("button","btn btn-sm btn-outline-danger",t("Remove","حذف"));remove.type="button";heading.append(remove);section.append(heading);
        const row=element("div","row g-2");
        const qty=numeric(1,20,1,true);qty.value=1;
        const price=numeric(s.price,9999999.999,"0.001",true);
        if(s.priceType===1){price.value=Number(s.price).toFixed(3);price.readOnly=true;}
        else price.placeholder=Number(s.price).toFixed(3);
        field(row,t("Quantity (same details)","الكمية بنفس التفاصيل"),qty);
        field(row,s.priceType===2?t("Inspected final price (KWD)","السعر النهائي بعد الفحص (د.ك)"):t("Price (KWD)","السعر (د.ك)"),price);
        const garment=input("text");garment.maxLength=150;field(row,t("Garment description (optional)","وصف الثوب (اختياري)"),garment);
        const instructions=element("textarea","form-control");instructions.rows=2;instructions.maxLength=500;field(row,t("Alteration instructions","تعليمات التعديل"),instructions,"col-12");
        section.append(row);
        const measurements=[];
        if(s.measurements.length)section.append(element("h3","h6 mt-3",t("Service measurements","قياسات الخدمة")));
        s.measurements.forEach((m,index)=>{
            const group=element("div","row g-2 mb-2");group.dataset.bookingMeasurement="";
            const name=(ar?m.nameAr:m.name)+" ("+m.unit+")";
            const current=numeric("0.01","9999999.99","0.01",m.isRequired),target=numeric("0.01","9999999.99","0.01",m.isRequired);
            field(group,t("Current ","الحالي: ")+name,current,"col-sm-6");
            field(group,t("Required ","المطلوب: ")+name,target,"col-sm-6");
            measurements.push({index,current,target});section.append(group);
        });
        const item={service:s,qty,price,garment,instructions,measurements};
        items.push(item);list.append(section);
        remove.addEventListener("click",()=>{items.splice(items.indexOf(item),1);section.remove();sync();});
        qty.addEventListener("input",sync);price.addEventListener("input",sync);
        select.value="";sync();(s.priceType===2?price:measurements[0]?.current??garment).focus();
    });
    form.addEventListener("submit",event=>{
        error.textContent="";
        const lines=items.map(x=>({serviceId:x.service.id,version:x.service.version,quantity:Number(x.qty.value),price:Number(x.price.value),
            garment:x.garment.value,instructions:x.instructions.value,measurements:x.measurements.map(m=>({index:m.index,
                current:m.current.value===""?null:Number(m.current.value),target:m.target.value===""?null:Number(m.target.value)}))}));
        if(!lines.length||lines.some(l=>l.measurements.some(m=>(m.current===null)!==(m.target===null)))){
            event.preventDefault();error.textContent=t("Enter both measurement values, or leave an optional pair blank.","أدخل قيمتي القياس أو اترك القياس الاختياري فارغاً.");return;
        }
        form.elements.payload.value=JSON.stringify(lines);
    });
    sync();
})();
