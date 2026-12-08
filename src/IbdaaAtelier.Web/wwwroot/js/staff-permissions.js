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
    function refresh() {
        const selected = new Set(inputs.filter(x => x.checked).map(x => x.value));
        // Delegation is never selected by Select all. It remains a separate explicit grant.
        for (const grant of grants) {
            if (!selected.has(grant.value)) grant.checked = false;
            grant.disabled = !selected.has(grant.value);
        }
        for (const group of groups) {
            const items = [...group.querySelectorAll('input[name="permissions"]')];
            const toggle = group.querySelector("[data-permission-group-all]");
            const n = items.filter(x => x.checked).length;
            toggle.checked = items.length > 0 && n === items.length;
            toggle.indeterminate = n > 0 && n < items.length;
        }
        count.textContent = ar ? selected.size + " / " + inputs.length + " محددة" : selected.size + " of " + inputs.length + " selected";
        all.disabled = selected.size === inputs.length;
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
        toggle.addEventListener("change", () => set([...group.querySelectorAll('input[name="permissions"]')], toggle.checked));
    }
    form.addEventListener("change", refresh);
    refresh();
})();
