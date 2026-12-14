(() => {
    "use strict";
    const form = document.querySelector('[data-staff="permissions"]');
    if (!form) return;
    const inputs = [...form.querySelectorAll('input[name="permissions"]')];
    const grants = [...form.querySelectorAll('input[name="grantable"]')];
    const groups = [...form.querySelectorAll("[data-permission-group]")];
    const all = form.querySelector("[data-permission-all]");
    const clear = form.querySelector("[data-permission-clear]");
    const count = form.querySelector("[data-permission-count]");
    const ar = document.documentElement.lang === "ar";
    const role=form.querySelector("select[name=role],input[data-create-role]");
    const available=()=>inputs.filter(x=>!x.disabled);
    function applyRole(){
        if(!role)return;
        const masks={2:Number(form.dataset.adminMask),4:Number(form.dataset.cashierMask),5:Number(form.dataset.tailorMask)};
        const defaults={2:0,4:Number(form.dataset.cashierDefault),5:masks[5]};
        for(const input of inputs){const allowed=(masks[role.value]&Number(input.value))!==0;input.disabled=!allowed;input.checked=allowed&&(defaults[role.value]&Number(input.value))!==0;const row=input.closest("[data-permission-row]");if(row)row.hidden=!allowed;}
        for(const grant of grants){grant.checked=false;grant.closest("label").hidden=role.value!=="2";}
        for(const group of groups)group.hidden=!group.querySelector('input[name="permissions"]:not(:disabled)');
        refresh();
    }
    function refresh() {
        const selected = new Set(available().filter(x => x.checked).map(x => x.value));
        // Delegation is never selected by Select all. It remains a separate explicit grant.
        for (const grant of grants) {
            if (!selected.has(grant.value)) grant.checked = false;
            grant.disabled = !selected.has(grant.value) || (role && role.value !== "2");
        }
        for (const group of groups) {
            const items = [...group.querySelectorAll('input[name="permissions"]:not(:disabled)')];
            const toggle = group.querySelector("[data-permission-group-all]");
            const n = items.filter(x => x.checked).length;
            toggle.checked = items.length > 0 && n === items.length;
            toggle.indeterminate = n > 0 && n < items.length;
        }
        count.textContent = ar ? selected.size + " / " + available().length + " محددة" : selected.size + " of " + available().length + " selected";
        all.disabled = selected.size === available().length;
        clear.disabled = selected.size === 0;
    }
    function set(items, value) {
        for (const input of items) if (!input.disabled) input.checked = value;
        refresh();
    }
    all.addEventListener("click", () => set(inputs, true));
    clear.addEventListener("click", () => set(inputs, false));
    for (const group of groups) {
        const toggle = group.querySelector("[data-permission-group-all]");
        toggle.addEventListener("change", () => set([...group.querySelectorAll('input[name="permissions"]:not(:disabled)')], toggle.checked));
    }
    form.addEventListener("change", refresh);
    if(role){role.addEventListener('change',applyRole);applyRole();}else refresh();
})();
