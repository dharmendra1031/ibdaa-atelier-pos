(() => {
    "use strict";
    const host=document.querySelector("[data-purchase-editor]");if(!host)return;
    const {draft:d, references:refs}=JSON.parse(host.querySelector("[data-purchase-data]").textContent);
    const root=host.querySelector("[data-purchase-fields]"),form=host.querySelector("[data-purchase-form]"),ar=host.dataset.ar==="true",locked=d.status!==1;
    const tr=(e,a)=>ar?a:e;
    function el(tag,cls,text){const x=document.createElement(tag);if(cls)x.className=cls;if(text!=null)x.textContent=text;return x;}
    let fieldSequence=0;
    function wrap(parent,label,input){const w=el("div","col-12 col-md-4");const l=el("label","form-label",label);input.id="purchase-field-"+(++fieldSequence);l.htmlFor=input.id;w.append(l,input);parent.append(w);return input;}
    function input(parent,label,obj,key,type,opts={}){
        const x=el("input","form-control");x.type=type;x.value=obj[key]??"";x.disabled=locked;x.required=!!opts.required;
        for(const k of ["min","max","step","maxLength"])if(opts[k]!=null)x[k]=opts[k];
        x.addEventListener("input",()=>{obj[key]=type==="number"?(x.value===""?null:x.valueAsNumber):x.value;});return wrap(parent,label,x);
    }
    function select(parent,label,value,choices,set,required=true){
        const x=el("select","form-select");x.disabled=locked;x.required=required;
        for(const [v,name] of choices){const o=el("option","",name);o.value=v==null?"":String(v);x.append(o);}
        x.value=value==null?"":String(value);x.addEventListener("change",()=>set(x.value));return wrap(parent,label,x);
    }
    const blank=()=>({materialId:null,productId:null,sizeId:null,colourId:null,quantity:1,unitPrice:null});
    if(!d.lines.length&&!locked)d.lines.push(blank());
    const header=el("div","row g-3 mb-3");root.append(header);
    input(header,tr("Purchase date","تاريخ الشراء"),d,"purchaseDate","date",{required:true});
    const supplierChoices=[[null,tr("Select supplier","اختر المورد")],...refs.suppliers.map(x=>[x.id,x.name])];
    if(d.supplierId&&!refs.suppliers.some(x=>x.id===d.supplierId))supplierChoices.push([d.supplierId,(d.supplierName||d.supplierId)+" ("+tr("inactive","غير نشط")+")"]);
    select(header,tr("Supplier","المورد"),d.supplierId,supplierChoices,v=>{d.supplierId=Number(v);const s=refs.suppliers.find(x=>x.id===d.supplierId);if(!d.id&&s){d.currency=s.currency;currency.value=s.currency;d.exchangeRate=s.currency==="KWD"?1:null;rate.value=d.exchangeRate??"";}});
    input(header,tr("Supplier invoice / reference","فاتورة المورد / المرجع"),d,"invoiceReference","text",{required:true,maxLength:100});
    select(header,tr("Purchase type","نوع الشراء"),d.purchaseKind,[[1,tr("Local","محلي")],[2,tr("Import","استيراد")]],v=>d.purchaseKind=Number(v));
    const currency=select(header,tr("Invoice currency","عملة الفاتورة"),d.currency,["KWD","MAD","SAR","AED","BHD","QAR","OMR","INR","USD","EUR"].map(c=>[c,c]),v=>{d.currency=v;d.exchangeRate=v==="KWD"?1:null;rate.value=d.exchangeRate??"";});
    const rate=input(header,tr("KWD per 1 invoice currency","د.ك لكل وحدة من عملة الفاتورة"),d,"exchangeRate","number",{required:true,min:"0.00000001",max:10000,step:"0.00000001"});
    for(const [key,name,arabic] of [["agentFeeKwd","Agent fee (KWD)","رسوم الوسيط (د.ك)"],["shippingKwd","Shipping (KWD)","الشحن (د.ك)"],["otherKwd","Other expenses (KWD)","مصاريف أخرى (د.ك)"]])input(header,tr(name,arabic),d,key,"number",{required:true,min:0,max:1000000000,step:"0.001"});
    input(header,tr("Notes","ملاحظات"),d,"notes","text",{maxLength:500});
    const lines=el("div","");root.append(el("h2","h5 mt-3",tr("Purchase lines","بنود الشراء")),lines);
    function renderLines(){
        lines.replaceChildren();
        d.lines.forEach((line,i)=>{
            const box=el("div","border rounded p-2 mb-2"),row=el("div","row g-2");box.append(el("strong","",String(i+1)),row);lines.append(box);
            const chosen=line.materialId?"M:"+line.materialId:line.productId?"P:"+line.productId:"";
            const items=[[null,tr("Select item","اختر الصنف")],...refs.materials.map(x=>["M:"+x.id,x.code+" — "+x.name+" ("+x.unitCode+")"]),...refs.products.map(x=>["P:"+x.id,x.code+" — "+x.name])];
            if(chosen&&!items.some(x=>x[0]===chosen))items.push([chosen,(line.itemName||chosen)+" ("+tr("unavailable","غير متاح")+")"]);
            select(row,tr("Material / ready-made item","مادة / منتج جاهز"),chosen,items,v=>{line.materialId=v.startsWith("M:")?Number(v.slice(2)):null;line.productId=v.startsWith("P:")?Number(v.slice(2)):null;line.sizeId=null;line.colourId=null;line.itemName=null;renderLines();});
            const m=refs.materials.find(x=>x.id===line.materialId);
            if(line.productId){
                for(const [key,options,label,arabic] of [["sizeId",refs.sizes,"Size","المقاس"],["colourId",refs.colours,"Colour","اللون"]]){
                    const available=options.filter(x=>x.productId===line.productId),choices=[[null,tr("Select / none","اختر / بدون")],...available.map(x=>[x.id,x.name])];
                    if(line[key]&&!available.some(x=>x.id===line[key]))choices.push([line[key],(key==="sizeId"?line.sizeName:line.colourName)||String(line[key])]);
                    select(row,tr(label,arabic),line[key],choices,v=>line[key]=v?Number(v):null,available.length>0);
                }
            }
            const places=m?.decimalPlaces??(line.productId?0:3);
            input(row,tr("Quantity / length","الكمية / الطول")+(m?" ("+m.unitCode+")":line.productId?" (PCS)":""),line,"quantity","number",{required:true,min:10**(-places),max:1000000,step:10**(-places)});
            input(row,tr("Unit cost in invoice currency","تكلفة الوحدة بعملة الفاتورة"),line,"unitPrice","number",{required:true,min:"0.000001",max:1000000,step:"0.000001"});
            if(m?.trackingType===2)box.append(el("small","text-secondary",tr("One individual fabric piece per line; quantity is its length in meters.","قطعة قماش فردية لكل سطر؛ الكمية هي طولها بالمتر.")));
            if(!locked){const remove=el("button","btn btn-outline-danger btn-sm mt-2",tr("Remove line","حذف البند"));remove.type="button";remove.addEventListener("click",()=>{d.lines.splice(i,1);if(!d.lines.length)d.lines.push(blank());renderLines();});box.append(remove);}
        });
    }
    renderLines();
    if(!locked){const add=el("button","btn btn-outline-primary",tr("Add line","إضافة بند"));add.type="button";add.addEventListener("click",()=>{if(d.lines.length<200){d.lines.push(blank());renderLines();}});root.append(add);host.querySelector("[data-purchase-save]").disabled=false;}
    form.addEventListener("submit",()=>{host.querySelector("[data-purchase-payload]").value=JSON.stringify(d);});
    for(const action of host.querySelectorAll("[data-purchase-cancel],[data-purchase-post]"))action.addEventListener("submit",e=>{if(!window.confirm(action.dataset.message))e.preventDefault();});
})();
