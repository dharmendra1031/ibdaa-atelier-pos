(() => {
    "use strict";
    const ar = document.documentElement.lang === "ar";
    const t = (en, arabic) => ar ? arabic : en;
    const dialog = document.createElement("dialog");
    dialog.className = "atelier-feedback";
    dialog.setAttribute("aria-labelledby", "atelier-feedback-title");
    dialog.setAttribute("aria-describedby", "atelier-feedback-message");
    dialog.innerHTML = '<div class="atelier-feedback-symbol" aria-hidden="true"></div><h2 id="atelier-feedback-title"></h2><p id="atelier-feedback-message" role="status" aria-live="polite"></p><button type="button" class="btn btn-primary"></button>';
    document.body.append(dialog);
    const symbol = dialog.querySelector("div"), title = dialog.querySelector("h2"), message = dialog.querySelector("p"), button = dialog.querySelector("button");
    let resolveClose = null;
    const labels = {
        processing: [t("Processing…", "جار المعالجة…"), t("Please wait. Do not submit again.", "يرجى الانتظار وعدم إعادة الإرسال."), ""],
        success: [t("Successfully saved", "تم الحفظ بنجاح"), t("Your changes have been saved.", "تم حفظ التغييرات."), "✓"],
        warning: [t("Action required", "يلزم اتخاذ إجراء"), t("Review the information and try again.", "راجع المعلومات وحاول مجدداً."), "!"],
        failed: [t("Unable to complete", "تعذر إكمال العملية"), t("The result could not be confirmed. Review the record before retrying.", "تعذر تأكيد النتيجة. راجع السجل قبل إعادة المحاولة."), "×"]
    };
    function show(state, detail) {
        const [heading, fallback, glyph] = labels[state];
        dialog.dataset.state = state;
        title.textContent = heading; message.textContent = detail || fallback; symbol.textContent = glyph;
        button.hidden = state === "processing";
        button.textContent = t("OK", "حسناً");
        dialog.setAttribute("aria-busy", String(state === "processing"));
        if (!dialog.open) dialog.showModal();
        if (!button.hidden) button.focus();
    }
    dialog.addEventListener("cancel", event => { if (dialog.dataset.state === "processing") event.preventDefault(); });
    button.addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", () => { const done = resolveClose; resolveClose = null; if (done) done(); });
    function start(detail) { show("processing", detail); }
    function finish(state, detail) { show(state, detail); return new Promise(resolve => { resolveClose = resolve; }); }
    window.AtelierFeedback = { start, finish };
    const busy = new WeakSet();
    const clearSecrets = form => {
        for (const field of form.querySelectorAll('input[type="password"],input[name="NationalId"],input[name="nationalId"]')) field.value = "";
    };
    async function describe(response) {
        const type = response.headers.get("content-type") || "";
        if (response.status >= 500) return "";
        if (response.status === 403) return t("Access denied. Check your permissions or sign in again.", "تم رفض الوصول. تحقق من صلاحياتك أو سجل الدخول مجدداً.");
        if (response.status === 429) return t("Too many requests. Please try again later.", "طلبات كثيرة. حاول مجدداً لاحقاً.");
        if (type.includes("application/json")) {
            const value = await response.json();
            return Array.isArray(value.errors) ? value.errors.filter(x => typeof x === "string").join("\n").slice(0, 1800) : "";
        }
        if (type.includes("text/plain")) return (await response.text()).slice(0, 1800);
        return "";
    }
    // Run after individual form handlers, so existing validation, payload creation and POS handlers take precedence.
    window.addEventListener("submit", async event => {
        const form = event.target, submitter = event.submitter;
        if (!(form instanceof HTMLFormElement) || event.defaultPrevented || form.hasAttribute("data-native-submit")) return;
        if ((submitter?.getAttribute("formmethod") || form.method).toLowerCase() !== "post") return;
        if ((submitter?.getAttribute("formtarget") || form.target || "_self") !== "_self") return;
        const url = new URL(submitter?.getAttribute("formaction") || form.action, location.href);
        if (url.origin !== location.origin) return;
        // Navigation controls do not represent saved business records.
        if (/\/(language|logout)\/?$/.test(url.pathname)) return;
        event.preventDefault();
        if (busy.has(form)) return;
        busy.add(form);
        const controls = [...form.elements].filter(x => !x.disabled && (x.type === "submit" || x.type === "image"));
        try {
            const payload = new FormData(form, submitter || undefined);
            controls.forEach(x => x.disabled = true);
            start();
            const response = await fetch(url, {method:"POST", body:payload, credentials:"same-origin", headers:{"X-Atelier-Form":"1"}});
            const type = response.headers.get("content-type") || "";
            if (response.ok && !response.redirected && type.includes("application/json")) {
                const value = await response.json();
                if (value.saved === true && typeof value.destination === "string") {
                    const destination = new URL(value.destination, location.href);
                    if (destination.origin !== location.origin) throw Error("Unexpected destination");
                    await finish("success", url.pathname.endsWith("/login") ? t("Signed in successfully.", "تم تسجيل الدخول بنجاح.") : undefined);
                    location.assign(destination.href);
                    return;
                }
            }
            clearSecrets(form);
            if (response.redirected) await finish("failed", t("Your session may have expired. Sign in and review the record before retrying.", "قد تكون جلستك انتهت. سجل الدخول وراجع السجل قبل إعادة المحاولة."));
            else if (!response.ok) await finish(response.status >= 500 || response.status === 403 ? "failed" : "warning", await describe(response));
            else await finish("failed");
        } catch {
            clearSecrets(form);
            await finish("failed");
        } finally {
            controls.forEach(x => x.disabled = false);
            busy.delete(form);
        }
    });
})();
