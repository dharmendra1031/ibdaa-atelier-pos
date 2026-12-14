(() => {
    const form=document.querySelector("[data-alteration-form]");
    if(!form)return;
    const list=form.querySelector("[data-alteration-measurements]");
    const template=form.querySelector("[data-alteration-template]");
    const add=form.querySelector("[data-add-measurement]");
    const rows=()=>Array.from(list.querySelectorAll("[data-alteration-measurement]"));
    const renumber=()=>{
        rows().forEach((row,i)=>row.querySelectorAll("[data-field]").forEach(field=>field.name="Measurements["+i+"]."+field.dataset.field));
        add.disabled=rows().length>=20;
    };
    const append=(m={},focus=false)=>{
        const row=template.content.firstElementChild.cloneNode(true);
        const values={Name:m.name??"",NameAr:m.nameAr??"",Unit:m.unit??"cm",IsRequired:String(m.isRequired??true)};
        for(const field of row.querySelectorAll("[data-field]"))field.value=values[field.dataset.field];
        row.querySelector("[data-remove-measurement]").addEventListener("click",()=>{row.remove();renumber();});
        list.append(row);renumber();
        if(focus)row.querySelector("input").focus();
    };
    const initial=JSON.parse(form.querySelector("[data-alteration-measurement-data]").textContent);
    initial.forEach(m=>append(m));
    add.addEventListener("click",()=>{if(rows().length<20)append({},true);});
    const active=form.querySelector("#IsActive");
    const minutes=form.querySelector("#WorkMinutes");
    const sync=()=>minutes.required=active.checked;
    active.addEventListener("change",sync);sync();
    form.addEventListener("submit",renumber);
    form.querySelector("[data-alteration-save]").disabled=false;
})();
