(() => {
    "use strict";
    const host=document.querySelector("[data-catalogue-editor]");
    if(!host)return;
    const root=host.querySelector("[data-editor-root]");
    const state=JSON.parse(host.querySelector("[data-editor-state]").textContent);
    const form=state.form,refs=state.references,product=host.dataset.catalogueEditor==="product";
    const ar=document.documentElement.lang==="ar";
    const tr=(en,arabic)=>ar?arabic:en;
    const el=(tag,cls,text)=>{const n=document.createElement(tag);if(cls)n.className=cls;if(text!=null)n.textContent=text;return n;};
    const expanded=new Set();
    const openPanel=key=>{expanded.add(key);const p=root.querySelector(`[data-editor-panel="${key}"]`);if(p)p.open=true;};
    function panel(parent,key,title){
        const details=el("details","mb-2");details.dataset.editorPanel=key;details.open=expanded.has(key);
        details.append(el("summary","fw-semibold",title));parent.append(details);return details;
    }
    const section=(title,key=null,count=null)=>{
        const n=el("section","border rounded p-3 mb-3");n.append(el("h2","h5",title));root.append(n);
        const names=product?{sizes:tr("Choose sizes","اختر المقاسات"),colours:tr("Choose colours","اختر الألوان"),measurements:tr("Customize measurements","تخصيص القياسات"),chart:tr("Edit size chart","تعديل جدول المقاسات"),photos:tr("Manage existing photos","إدارة الصور الحالية")}:{};
        return key?panel(n,key,(names[key]||tr("Configure","إعداد"))+(count===null?"":" ("+count+")")):n;
    };
    const grid=(parent)=>{const n=el("div","row g-2");parent.append(n);return n;};
    const wrap=(parent,title,input)=>{const n=el("label","col-12 col-md-6 col-xl-4");n.append(el("span","form-label d-block",title),input);parent.append(n);return input;};
    const input=(parent,title,obj,key,opts={})=>{
        const n=el(opts.area?"textarea":"input","form-control");
        if(!opts.area)n.type=opts.type||"text";
        n.value=obj[key]??"";
        if(product&&obj===form&&key==="price"&&!form.id&&form.price===0)n.value="";
        n.dataset.fieldKey=key;
        if(opts.maxLength)n.maxLength=opts.maxLength;
        if(opts.min!=null)n.min=opts.min;
        if(opts.step)n.step=opts.step;
        n.required=!!opts.required;n.readOnly=!!opts.readOnly;
        n.addEventListener("input",()=>{obj[key]=opts.type==="number"?(n.value===""?null:n.valueAsNumber):n.value;delete obj._templateCategory;if(opts.change)opts.change();});
        return wrap(parent,title,n);
    };
    const check=(parent,title,obj,key,change)=>{
        const n=el("label","col-12 col-md-6 d-flex gap-2 align-items-center");
        const c=el("input","form-check-input");c.type="checkbox";c.checked=!!obj[key];c.dataset.fieldKey=key;
        c.addEventListener("change",()=>{obj[key]=c.checked;delete obj._templateCategory;if(change)change();});
        n.append(c,el("span","",title));parent.append(n);
    };
    const select=(parent,title,obj,key,options,change)=>{
        const n=el("select","form-select");
        n.setAttribute("aria-label",title);
        for(const [value,label] of options){const o=el("option","",label);o.value=value==null?"":String(value);n.append(o);}
        n.value=String(obj[key]??"");
        n.addEventListener("change",()=>{obj[key]=n.value===""?null:Number(n.value);delete obj._templateCategory;if(change)change();});
        return wrap(parent,title,n);
    };
    const button=(parent,text,fn)=>{const b=el("button","btn btn-sm btn-outline-primary",text);b.type="button";b.addEventListener("click",fn);parent.append(b);return b;};
    const bilingual=(o)=>ar?(o.nameAr||o.name):(o.name||o.nameAr);
    let sequence=0;
    const keyFor=o=>o._key??(o._key=++sequence);
    for(const list of [form.sizes||[],form.colours||[],form.measurements])for(const item of list)keyFor(item);
    const chart=new Map();
    if(product)for(const cell of form.chart){const s=form.sizes[cell.sizeIndex],m=form.measurements[cell.measurementIndex];if(s&&m)chart.set(keyFor(s)+":"+keyFor(m),cell.value);}
    const refresh=()=>{
        for(const p of root.querySelectorAll("details[data-editor-panel]")) {
            if(p.open)expanded.add(p.dataset.editorPanel);else expanded.delete(p.dataset.editorPanel);
        }
        root.replaceChildren();render();
    };
    const number={type:"number",min:0,step:"1",required:true};
    const text=(maxLength,required=true)=>({maxLength,required});
    const normalize=v=>String(v??"").trim().toLowerCase();
    const sameMeasurement=(a,b)=>a.inputType===b.inputType&&normalize(a.name)===normalize(b.name)&&normalize(a.nameAr)===normalize(b.nameAr);
    const measurementType=m=>m.inputType===1?tr("Numeric","رقمي"):m.inputType===2?tr("Text","نص"):tr("Selection","اختيار");
    const mappedMeasurement=choice=>form.measurements.find(x=>x.measurementId===choice.measurementId||sameMeasurement(x,choice));
    function remove(parent,list,item){
        button(parent,tr("Remove from this form","إزالة من النموذج"),()=>{list.splice(list.indexOf(item),1);refresh();});
    }
    const optionSearch={sizes:"",colours:""},optionScroll={sizes:0,colours:0};
    const removedOptions={sizes:new Map(),colours:new Map()};
    function renderOptions(title,list,available,colour){
        const kind=colour?"colours":"sizes";
        const required=colour?form.requireColour:form.requireSize;
        const sec=section(title,kind,list.filter(x=>x.isActive).length);
        const flags=el("div","row g-2 mb-2");sec.before(flags);
        check(flags,colour?tr("Colour required","اللون إلزامي"):tr("Size required","المقاس إلزامي"),form,colour?"requireColour":"requireSize",()=>{if(colour?form.requireColour:form.requireSize)openPanel(kind);refresh();});
        const selected=el("p","small text-secondary mb-2",list.filter(x=>x.isActive).map(bilingual).filter(Boolean).join(" · ")||tr("None selected","لم يتم التحديد"));sec.before(selected);
        sec.append(el("p","small text-secondary mb-2",required?tr("Required at booking. Select at least one active option.","إلزامي عند الحجز. اختر خياراً نشطاً واحداً على الأقل."):tr("Select existing options or create a new one if needed.","اختر خيارات موجودة أو أنشئ خياراً عند الحاجة.")));
        const search=el("input","form-control mb-2");search.type="search";search.value=optionSearch[kind];
        search.setAttribute("aria-label",colour?tr("Search colours","بحث الألوان"):tr("Search sizes","بحث المقاسات"));
        search.placeholder=search.getAttribute("aria-label");search.dataset.optionSearch=kind;sec.append(search);
        const picker=el("div","border rounded p-2 mb-2");picker.style.maxHeight="14rem";picker.style.overflowY="auto";picker.dataset.optionChecklist=kind;sec.append(picker);
        const draw=()=>{
            picker.replaceChildren();const g=grid(picker);
            const query=normalize(optionSearch[kind]);
            const choices=available.filter(x=>x.isActive!==false&&[x.name,x.nameAr].some(v=>normalize(v).includes(query)));
            if(!choices.length)g.append(el("p","small text-secondary",tr("No matching options","لا توجد خيارات مطابقة")));
            for(const choice of choices){
                const current=list.find(x=>x.id===choice.id);
                const label=el("label","col-12 col-sm-6 col-xl-4 d-flex gap-2 align-items-center");
                const c=el("input","form-check-input flex-shrink-0");c.type="checkbox";c.checked=!!current?.isActive;c.dataset.optionChoice=String(choice.id);
                c.setAttribute("aria-label",bilingual(choice)+(choices.some(x=>x!==choice&&bilingual(x)===bilingual(choice))?" — "+choice.id:""));
                const caption=el("span","",bilingual(choice));
                if(colour&&/^#[0-9a-f]{6}$/i.test(choice.hexCode||"")){const swatch=el("span","border rounded flex-shrink-0");swatch.style.width="1rem";swatch.style.height="1rem";swatch.style.backgroundColor=choice.hexCode;swatch.setAttribute("aria-hidden","true");label.append(swatch);}
                label.prepend(c);label.append(caption);
                if(current&&!current.isActive)label.append(el("small","text-secondary",tr("(inactive)","(غير نشط)")));
                c.addEventListener("change",()=>{
                    optionScroll[kind]=picker.scrollTop;
                    if(c.checked&&current){current.isActive=true;}
                    else if(c.checked){const copy=removedOptions[kind].get(choice.id)??{...choice,isActive:true,displayOrder:Math.max(-1,...list.map(x=>x.displayOrder??0))+1};copy.isActive=true;keyFor(copy);list.push(copy);removedOptions[kind].delete(choice.id);}
                    else if(!c.checked&&current){removedOptions[kind].set(choice.id,current);list.splice(list.indexOf(current),1);}
                    refresh();
                    root.querySelector('[data-option-checklist="'+kind+'"] [data-option-choice="'+choice.id+'"]')?.focus({preventScroll:true});
                });
                g.append(label);
            }
            picker.scrollTop=optionScroll[kind];
        };
        search.addEventListener("input",()=>{optionSearch[kind]=search.value;optionScroll[kind]=0;draw();});draw();
        button(sec,tr("Create new","إنشاء جديد"),()=>{
            const item={id:null,name:"",nameAr:"",hexCode:null,displayOrder:Math.max(-1,...list.map(x=>x.displayOrder??0))+1,isActive:true};
            keyFor(item);list.push(item);refresh();root.querySelector('[data-option-row="'+keyFor(item)+'"] input')?.focus();
        });
        for(const item of list){
            const row=el("div",item.id?"border-bottom py-2":"border rounded p-2 mt-2");row.dataset.optionRow=String(keyFor(item));sec.append(row);
            if(item.id){
                const head=el("div","d-flex flex-wrap gap-2 align-items-center");
                head.append(el("strong","",bilingual(item)),el("small","text-secondary",ar?item.name:item.nameAr));row.append(head);
                const settings=panel(row,"option-"+keyFor(item),tr("Option settings","إعدادات الخيار")),g=grid(settings);
                input(g,tr("Display order","الترتيب"),item,"displayOrder",number);check(g,tr("Active","نشط"),item,"isActive",refresh);
                button(row,tr("Remove from this form","إزالة من النموذج"),()=>{removedOptions[kind].set(item.id,item);list.splice(list.indexOf(item),1);refresh();});
            }else{
                const g=grid(row);
                input(g,tr("English name","الاسم الإنجليزي"),item,"name",text(colour?200:50));
                input(g,tr("Arabic name","الاسم العربي"),item,"nameAr",text(colour?200:50));
                if(colour)input(g,tr("Hex colour (optional)","رمز اللون (اختياري)"),item,"hexCode",{maxLength:7});
                input(g,tr("Display order","الترتيب"),item,"displayOrder",number);check(g,tr("Active","نشط"),item,"isActive",refresh);remove(row,list,item);
            }
        }
    }
    function applyDefaults(){
        if(product&&form.type===1)return;
        const defaults=refs.categoryDefaults?.[form.categoryId]||[];
        for(const item of defaults){
            if(form.measurements.some(x=>x.measurementId===item.measurementId||
                (x.code||"").toUpperCase()===item.code.toUpperCase()||sameMeasurement(x,item)))continue;
            const copy={...item,displayOrder:nextMeasurementOrder(),_templateCategory:form.categoryId};keyFor(copy);form.measurements.push(copy);
        }
    }
    // Shared one-click measurement selection; keep draft settings when a field is reselected.
    let measurementSearch="",measurementScroll=0,selectedMeasurementsOnly=false;
    const removedMeasurements=new Map();
    const nextMeasurementOrder=()=>Math.max(-1,...form.measurements.map(x=>x.displayOrder??0))+1;
    function measurementChecklist(parent){
        const search=el("input","form-control mb-2");search.type="search";
        search.placeholder=tr("Search measurements","بحث القياسات");search.setAttribute("aria-label",search.placeholder);
        search.dataset.measurementSearch="true";search.value=measurementSearch;
        const count=el("p","small text-secondary mb-1");
        count.textContent=form.measurements.filter(x=>x.isActive).length+tr(" active measurements"," قياسات نشطة");
        const list=el("div","border rounded p-2 mb-2");
        list.style.maxHeight="14rem";list.style.overflowY="auto";list.dataset.measurementChecklist="true";
        const toolbar=el("div","d-flex flex-wrap align-items-center gap-2 mb-2");
        search.classList.remove("mb-2");search.classList.add("w-auto","flex-grow-1");
        toolbar.append(search);
        const filter=button(toolbar,tr("Selected only","المحدد فقط"),()=>{
            selectedMeasurementsOnly=!selectedMeasurementsOnly;measurementScroll=0;draw();
        });
        filter.dataset.measurementSelectedFilter="true";
        const reset=button(toolbar,tr("Clear search","مسح البحث"),()=>{measurementSearch="";search.value="";measurementScroll=0;draw();search.focus();});
        reset.dataset.measurementClearSearch="true";
        count.setAttribute("aria-live","polite");
        parent.append(toolbar,count,list);
        const choices=refs.measurements.filter(x=>x.isActive!==false);
        const draw=()=>{
            list.replaceChildren();
            const query=normalize(measurementSearch);
            filter.setAttribute("aria-pressed",String(selectedMeasurementsOnly));
            filter.classList.toggle("active",selectedMeasurementsOnly);
            reset.hidden=!measurementSearch;
            const visible=choices.filter(x=>(!selectedMeasurementsOnly||mappedMeasurement(x))&&[x.name,x.nameAr,x.code].some(v=>normalize(v).includes(query)));
            count.textContent=form.measurements.filter(x=>x.isActive).length+tr(" active measurements"," قياسات نشطة")+ " · "+visible.length+tr(" matching choices"," خيارات مطابقة");
            if(!visible.length)list.append(el("p","small text-secondary mb-0",selectedMeasurementsOnly&&!query?tr("No existing measurements selected","لم يتم تحديد قياسات موجودة"):tr("No matching measurements","لا توجد قياسات مطابقة")));
            const g=grid(list);
            for(const choice of visible){
                const current=mappedMeasurement(choice);
                const repeated=choices.some(x=>x!==choice&&normalize(bilingual(x))===normalize(bilingual(choice)));
                const label=repeated?bilingual(choice)+" — "+measurementType(choice)+" · "+choice.code:bilingual(choice);
                const row=el("label","col-12 col-sm-6 col-xl-4 d-flex gap-2 align-items-center");
                const c=el("input","form-check-input flex-shrink-0");c.type="checkbox";c.checked=!!current?.isActive;
                c.dataset.measurementChoice=String(choice.measurementId);
                c.addEventListener("change",()=>{
                    measurementScroll=list.scrollTop;
                    if(c.checked&&current){current.isActive=true;delete current._templateCategory;}
                    else if(c.checked){
                        const saved=removedMeasurements.get(choice.measurementId);
                        const copy=saved??{...choice,isActive:true,displayOrder:nextMeasurementOrder()};
                        copy.isActive=true;keyFor(copy);form.measurements.push(copy);removedMeasurements.delete(choice.measurementId);
                    }else if(current){
                        removedMeasurements.set(choice.measurementId,current);
                        form.measurements.splice(form.measurements.indexOf(current),1);
                    }
                    refresh();
                    (root.querySelector('[data-measurement-choice="'+choice.measurementId+'"]')||root.querySelector("[data-measurement-selected-filter]"))?.focus({preventScroll:true});
                });
                row.append(c,el("span","",label));
                if(current&&!current.isActive)row.append(el("small","text-secondary",tr("(inactive)","(غير نشط)")));
                g.append(row);
            }
            list.scrollTop=measurementScroll;
        };
        search.addEventListener("input",()=>{measurementSearch=search.value;measurementScroll=0;draw();});
        draw();
        if(!product)button(parent,tr("New measurement","قياس جديد"),()=>{
            const item={measurementId:null,code:"",name:"",nameAr:"",inputType:1,unit:"cm",methodPolicy:0,minValue:null,maxValue:null,isRequired:false,choicesJson:null,displayOrder:nextMeasurementOrder(),isActive:true};
            const key=keyFor(item);form.measurements.push(item);refresh();
            root.querySelector('[data-new-measurement-key="'+key+'"] input')?.focus();
        });
    }
    function renderMeasurements(){
        const sec=section(tr(product?"Product measurements":"Default measurements",product?"قياسات المنتج":"القياسات الافتراضية"),product?"measurements":null,form.measurements.filter(x=>x.isActive).length);
        if(product){
            const names=form.measurements.filter(x=>x.isActive).map(bilingual);
            const summary=el("p","small text-secondary mb-2",names.length?names.join(" · "):tr("No measurements selected","لم يتم اختيار قياسات"));
            summary.dataset.measurementSummary="true";
            sec.before(summary);
            const fields=form.measurements.filter(x=>x.isActive);
            if(fields.length){
                const scroll=el("div","table-responsive");const table=el("table","table table-sm align-middle mb-2");scroll.append(table);
                const head=el("thead"),hr=el("tr");for(const label of [tr("Measurement","القياس"),tr("Unit / type","الوحدة / النوع"),tr("Required","إلزامي")]){const th=el("th","",label);th.scope="col";hr.append(th);}head.append(hr);table.append(head);
                const body=el("tbody");for(const item of fields){const row=el("tr");row.append(el("td","",bilingual(item)),el("td","",item.inputType===1?(item.unit||"—"):measurementType(item)),el("td","",item.isRequired?tr("Yes","نعم"):tr("No","لا")));body.append(row);}table.append(body);sec.before(scroll);summary.classList.add("visually-hidden");
            }
        }
        if(product&&form.categoryId){
            const defaults=refs.categoryDefaults?.[form.categoryId]||[];
            const missing=defaults.filter(item=>!form.measurements.some(x=>x.measurementId===item.measurementId||(x.code||"").toUpperCase()===item.code.toUpperCase()||sameMeasurement(x,item))).length;
            const add=button(sec,tr("Add category defaults","إضافة قياسات الفئة"),()=>{applyDefaults();refresh();});
            add.disabled=missing===0;
            const hint=el("small","d-block text-secondary my-1",missing?missing+tr(" category defaults available to add"," قياسات افتراضية متاحة للإضافة"):tr("No additional category defaults","لا توجد قياسات افتراضية إضافية"));
            sec.append(hint);
        }
        if(product)sec.append(el("p","small text-secondary",tr("Category defaults are copied once. Customize only when needed; existing product measurements are not automatically replaced.","تُنسخ قياسات الفئة مرة واحدة. خصصها عند الحاجة؛ لا تُستبدل قياسات المنتج تلقائياً.")));
        measurementChecklist(sec);
        if(!product)sec.append(el("p","small text-secondary",tr("New measurements are saved or reused when you save the category.","تُحفظ القياسات الجديدة أو يُعاد استخدامها عند حفظ الفئة.")));
        for(const item of form.measurements){
            const row=el("div","border rounded p-2 mb-2");sec.append(row);
            row.dataset.measurementRow=String(item.measurementId);
            const heading=el("div","d-flex flex-wrap align-items-center gap-2 mb-2");
            heading.append(el("strong","",bilingual(item)),
                el("span","text-secondary small",item.inputType===1?tr("Numeric","رقمي"):item.inputType===2?tr("Text","نص"):tr("Selection","اختيار")));
            row.append(heading);
            if(!product&&item.measurementId==null){
                row.dataset.newMeasurementKey=String(keyFor(item));
                heading.replaceChildren(el("strong","",tr("New measurement","قياس جديد")));
                const definition=grid(row);
                input(definition,tr("English measurement name","اسم القياس بالإنجليزية"),item,"name",text(100));
                input(definition,tr("Arabic measurement name","اسم القياس بالعربية"),item,"nameAr",text(100));
                select(definition,tr("Input type","نوع الإدخال"),item,"inputType",[[1,tr("Numeric","رقمي")],[2,tr("Text","نص")],[3,tr("Selection","اختيار")]],()=>{
                    item.unit=item.inputType===1?"cm":null;item.methodPolicy=0;item.minValue=null;item.maxValue=null;
                    item.choicesJson=item.inputType===3?"[]":null;
                    refresh();
                });
            }
            const flags=grid(row);
            const advanced=panel(row,"measurement-"+keyFor(item),tr("Measurement settings","إعدادات القياس"));
            const status=flags;
            check(status,tr("Required","إلزامي"),item,"isRequired",product?refresh:undefined);
            check(status,tr("Active","نشط"),item,"isActive",refresh);
            const g=grid(advanced);
            if(item.inputType===1){
                input(g,tr("Unit","الوحدة"),item,"unit",text(10));
                select(g,tr("Measurement method","طريقة القياس"),item,"methodPolicy",[[0,tr("None","بدون")],[1,tr("Body","الجسم")],[2,tr("Flat garment","الثوب مسطح")],[3,tr("Choose at POS","اختيار عند البيع")]]);
                input(g,tr("Minimum","الحد الأدنى"),item,"minValue",{type:"number",min:0,step:".01"});
                input(g,tr("Maximum","الحد الأعلى"),item,"maxValue",{type:"number",min:0,step:".01"});
            }
            if(item.inputType===3){
                let choices=[];try{choices=JSON.parse(item.choicesJson||"[]");}catch{}
                const group=el("div","col-12");g.append(group);
                const draw=()=>{
                    group.replaceChildren();
                    const sync=()=>item.choicesJson=JSON.stringify(choices);
                    choices.forEach((choice,i)=>{
                        const line=grid(group);
                        input(line,tr("Choice code","رمز الخيار"),choice,"code",{...text(40),change:sync});
                        input(line,tr("English choice","الخيار الإنجليزي"),choice,"name",{...text(100),change:sync});
                        input(line,tr("Arabic choice","الخيار العربي"),choice,"nameAr",{...text(100),change:sync});
                        button(line,tr("Remove choice","حذف الخيار"),()=>{choices.splice(i,1);sync();draw();});
                    });
                    button(group,tr("Add choice","إضافة خيار"),()=>{choices.push({code:"",name:"",nameAr:""});sync();draw();});
                };draw();
            }
            input(g,tr("Display order","الترتيب"),item,"displayOrder",number);
            remove(row,form.measurements,item);
        }
    }
    function renderChart(){
        const sizes=form.sizes.filter(x=>x.isActive),fields=form.measurements.filter(x=>x.isActive&&x.inputType===1);
        if(!sizes.length||!fields.length)return;
        const sec=section(tr("Size chart","جدول المقاسات"),"chart");
        const sc=el("div","table-responsive");sec.append(sc);const table=el("table","table table-bordered");sc.append(table);
        const head=el("tr");head.append(el("th","",tr("Size","المقاس")));for(const f of fields)head.append(el("th","",bilingual(f)+" ("+f.unit+")"));table.append(head);
        for(const s of sizes){const row=el("tr");row.append(el("th","",bilingual(s)));for(const f of fields){
            const td=el("td");const n=el("input","form-control");n.type="number";n.min=f.minValue??0;if(f.maxValue!=null)n.max=f.maxValue;n.step=".01";n.style.minWidth="6rem";
            const key=keyFor(s)+":"+keyFor(f);n.value=chart.get(key)??"";n.setAttribute("aria-label",bilingual(s)+" "+bilingual(f));
            n.addEventListener("input",()=>{if(n.value==="")chart.delete(key);else chart.set(key,n.valueAsNumber);});td.append(n);row.append(td);
        }table.append(row);}
    }
    let tailoringDraft=null,newPrimaryPhoto=null;
    let redrawNewPhotos=()=>{};
    function render(){
        const materials=host.querySelector("[data-inline-materials]");
        if(materials){materials.hidden=form.type!==2;materials.disabled=form.type!==2;}
        const basic=grid(section(tr("Basic details","البيانات الأساسية")));
        if(product){
            select(basic,tr("Category","الفئة"),form,"categoryId",[[null,tr("Select","اختر")],...refs.categories.filter(x=>x.isActive||x.id===form.categoryId).map(x=>[x.id,bilingual(x)])],()=>{removedMeasurements.clear();if(!form.id){form.measurements=form.measurements.filter(x=>!x._templateCategory||x._templateCategory===form.categoryId);if(form.type===2)applyDefaults();}refresh();}).required=true;
            if(form.id){const note=el("small","col-12 text-secondary",tr("Changing category keeps this product's measurements. Review them before saving; Add category defaults is available under Product measurements.","تغيير الفئة يحافظ على قياسات المنتج. راجعها قبل الحفظ؛ يمكن إضافة قياسات الفئة من قسم قياسات المنتج."));basic.append(note);}
            const types=form.id?(form.type===1?[[1,tr("Ready-made","جاهز")]]:[[2,tr("Made-to-measure","تفصيل")]]):[[1,tr("Ready-made","جاهز")],[2,tr("Made-to-measure","تفصيل")]];
            const typeSelect=select(basic,tr("Product type","نوع المنتج"),form,"type",types,()=>{
                removedMeasurements.clear();
                if(form.type===1){
                    tailoringDraft={categoryId:form.categoryId,minutes:form.productionMinutes,measurements:form.measurements,chart:new Map(chart)};
                    form.productionMinutes=null;form.measurements=[];form.chart=[];chart.clear();
                }
                if(form.type===2&&!form.id){
                    if(tailoringDraft){
                        form.productionMinutes=tailoringDraft.minutes;
                        form.measurements=tailoringDraft.measurements.filter(x=>!x._templateCategory||x._templateCategory===form.categoryId);
                        for(const [key,value] of tailoringDraft.chart)chart.set(key,value);
                        tailoringDraft=null;
                    }
                    applyDefaults();
                }
                refresh();
            });typeSelect.disabled=!!form.id;
            if(form.type===1&&tailoringDraft)basic.append(el("p","col-12 small text-secondary mb-0",tr("Ready-made does not use tailoring measurements. Switch back before saving to restore your draft.","المنتج الجاهز لا يستخدم قياسات التفصيل. عد إلى التفصيل قبل الحفظ لاستعادة المسودة.")));
            if(form.id)input(basic,tr("Product code","رمز المنتج"),form,"code",{...text(30),readOnly:true});
        }
        input(basic,tr("English name","الاسم الإنجليزي"),form,"name",text(product?200:150));
        input(basic,tr("Arabic name","الاسم العربي"),form,"nameAr",text(product?200:150));
        if(product){
            input(basic,tr("Price (KWD)","السعر (د.ك)"),form,"price",{type:"number",min:".001",step:".001",required:true});
            if(form.type!==1)input(basic,tr("Production minutes","دقائق الإنتاج"),form,"productionMinutes",{type:"number",min:1,step:1,required:form.isActive});
        }else input(basic,tr("Display order","الترتيب"),form,"displayOrder",number);
        check(basic,tr("Active","نشط"),form,"isActive",refresh);
        if(product){
            basic.append(el("p","col-12 small text-secondary mb-0",form.isActive?tr("Active: available for POS once saved.","نشط: متاح للبيع بعد الحفظ."):tr("Inactive: saved but not available for new POS bookings.","غير نشط: محفوظ وغير متاح للحجوزات الجديدة.")));
            if(!form.id)basic.append(el("p","col-12 small text-secondary mb-0",tr("Category changes replace unedited category defaults and retain your custom measurements. Review the measurement list before saving.","تغيير الفئة يستبدل القياسات الافتراضية غير المعدلة ويحتفظ بقياساتك المخصصة. راجع قائمة القياسات قبل الحفظ.")));
            const optional=panel(basic,"optional",tr("Additional settings (optional)","إعدادات إضافية (اختياري)"));optional.classList.add("col-12");
            const fields=grid(optional);
            if(!form.id){
                const code=input(fields,tr("Product code","رمز المنتج"),form,"code",{maxLength:30});
                code.placeholder=tr("Automatic if blank","تلقائي عند تركه فارغاً");
            }
            input(fields,tr("English description","الوصف الإنجليزي"),form,"description",{area:true,maxLength:20000});
            input(fields,tr("Arabic description","الوصف العربي"),form,"descriptionAr",{area:true,maxLength:20000});
            input(fields,tr("Discount price (KWD)","سعر الخصم (د.ك)"),form,"discount",{type:"number",min:".001",step:".001"});
        }
        if(!product||form.type!==1)renderMeasurements();
        if(product){renderOptions(tr("Sizes","المقاسات"),form.sizes,refs.sizes,false);renderOptions(tr("Colours","الألوان"),form.colours,refs.colours,true);}
        if(product&&form.type===2)renderChart();
        if(product){
            if(!form.images.length)return;
            const sec=section(tr("Existing photos","الصور الحالية"),"photos",form.images.length);
            for(const image of form.images){const row=grid(sec);const preview=el("img","img-thumbnail");preview.src="/products/gallery-image?id="+encodeURIComponent(form.id)+"&imageId="+encodeURIComponent(image.id);preview.alt=bilingual(form);preview.loading="lazy";preview.style.maxWidth="120px";preview.style.maxHeight="120px";preview.style.objectFit="contain";const previewCell=el("div","col-12");previewCell.append(preview);row.append(previewCell);input(row,tr("Display order","الترتيب"),image,"displayOrder",number);check(row,tr("Active","نشط"),image,"isActive",()=>{if(!image.isActive)image.isPrimary=false;refresh();});check(row,tr("Primary photo","الصورة الرئيسية"),image,"isPrimary",()=>{if(image.isPrimary){image.isActive=true;for(const other of form.images)if(other!==image)other.isPrimary=false;newPrimaryPhoto=null;redrawNewPhotos();}refresh();});}
        }
    }
    // Hidden configuration is still validated. Reveal the section before native validation focuses it.
    host.addEventListener("invalid",event=>{
        for(let p=event.target.closest("details");p;p=p.parentElement?.closest("details"))p.open=true;
    },true);
    host.addEventListener("submit",event=>{
        if(product){
            root.querySelectorAll("[data-product-error]").forEach(x=>x.remove());
            const fail=(key,message,field=null)=>{
                event.preventDefault();
                let target=key?root.querySelector('[data-editor-panel="'+key+'"]'):root.querySelector("section");
                if(key)openPanel(key);
                target=target||root;
                const error=el("p","text-danger small mb-2",message);error.dataset.productError="";error.setAttribute("role","alert");target.prepend(error);
                const control=field?target.querySelector('[data-field-key="'+field+'"]'):target.querySelector('input:not([type="hidden"]),select,button');
                control?.focus();error.scrollIntoView({block:"nearest"});
            };
            if(form.discount!=null&&form.discount>=form.price){fail("optional",tr("Discount price must be lower than the regular price.","يجب أن يكون سعر الخصم أقل من السعر العادي."),"discount");return;}
            for(const [kind,required,available] of [["sizes",form.requireSize,refs.sizes],["colours",form.requireColour,refs.colours]]){
                const options=form[kind];
                if(form.isActive&&required&&!options.some(x=>x.isActive)){fail(kind,tr("Select at least one active option before saving.","اختر خياراً نشطاً واحداً على الأقل قبل الحفظ."));return;}
                const drafts=options.filter(x=>!x.id);
                if(kind==="colours"&&drafts.some(x=>normalize(x.name)===normalize(x.nameAr)||
                    !/[A-Za-z]/.test(x.name||"")||!/(?=[\u0600-\u06ff])\p{L}/u.test(x.nameAr||""))){
                    fail(kind,tr("Colours: enter distinct English and Arabic names.","الألوان: أدخل اسمين مختلفين بالإنجليزية والعربية."));
                    return;
                }
                const same=(x,y)=>normalize(x.name)===normalize(y.name)&&normalize(x.nameAr)===normalize(y.nameAr);
                if(drafts.some(x=>available.some(y=>same(x,y))||drafts.some(y=>x!==y&&same(x,y)))){fail(kind,tr("This option already exists. Select the existing option instead of creating it again.","هذا الخيار موجود بالفعل. اختر الخيار الموجود بدلاً من إنشائه مجدداً."));return;}
            }
            form.chart=[];
            if(form.type===1){form.productionMinutes=null;for(const m of form.measurements)m.isActive=false;}
            if(form.type===2)form.sizes.forEach((s,si)=>form.measurements.forEach((f,mi)=>{
                const value=chart.get(keyFor(s)+":"+keyFor(f));if(s.isActive&&f.isActive&&f.inputType===1&&value!==undefined)form.chart.push({sizeIndex:si,measurementIndex:mi,value});
            }));
            for(const c of form.colours)if(c.hexCode==="")c.hexCode=null;
        }
        host.querySelector("[data-editor-payload]").value=JSON.stringify(form,(k,v)=>k==="_key"||k==="_templateCategory"?undefined:v);
    });
    if(product&&form.type===2&&!form.id&&form.measurements.length===0&&form.categoryId)applyDefaults();
    if(product){
        const photos=host.querySelector("#newCataloguePhotos"),previews=host.querySelector("[data-new-photo-preview]"),primaryInput=host.querySelector("[data-new-primary-photo]");
        let urls=[];
        const drawPhotos=()=>{
            urls.forEach(url=>URL.revokeObjectURL(url));urls=[];previews.replaceChildren();
            const files=Array.from(photos.files);
            if(newPrimaryPhoto!=null&&newPrimaryPhoto>=files.length)newPrimaryPhoto=null;
            primaryInput.value=newPrimaryPhoto??"";
            const invalid=files.length>5||files.some(f=>f.size>5*1024*1024);
            photos.setCustomValidity(invalid?tr("Choose up to five photos, each no larger than 5 MB.","اختر حتى خمس صور، لا تتجاوز كل صورة ٥ ميغابايت."):"");
            if(invalid){previews.append(el("p","text-danger",photos.validationMessage));return;}
            if(newPrimaryPhoto!=null)previews.append(el("p","small text-secondary w-100 mb-0",tr("The selected new photo will replace the current primary photo when saved.","ستحل الصورة الجديدة المحددة محل الصورة الرئيسية الحالية عند الحفظ.")));
            for(const [index,file] of files.entries()){
                const cell=el("div","border rounded p-2");
                const img=el("img","d-block img-thumbnail");const url=URL.createObjectURL(file);urls.push(url);img.src=url;img.alt=file.name;img.style.width="100px";img.style.height="100px";img.style.objectFit="contain";
                cell.append(img,el("small","d-block text-break",file.name));
                const choose=button(cell,newPrimaryPhoto===index?tr("Primary photo selected","تم اختيار الصورة الرئيسية"):tr("Set as primary","تعيين كرئيسية"),()=>{newPrimaryPhoto=index;drawPhotos();});
                choose.setAttribute("aria-pressed",String(newPrimaryPhoto===index));
                choose.dataset.newPhotoPrimary=String(index);
                button(cell,tr("Remove photo","إزالة الصورة"),()=>{const transfer=new DataTransfer();files.forEach((f,i)=>{if(i!==index)transfer.items.add(f);});if(newPrimaryPhoto===index)newPrimaryPhoto=null;else if(newPrimaryPhoto!=null&&newPrimaryPhoto>index)newPrimaryPhoto--;photos.files=transfer.files;drawPhotos();});
                previews.append(cell);
            }
        };
        redrawNewPhotos=drawPhotos;
        photos.addEventListener("change",()=>{newPrimaryPhoto=null;drawPhotos();});
    }
    render();host.querySelector("[data-editor-save]").disabled=false;
})();
