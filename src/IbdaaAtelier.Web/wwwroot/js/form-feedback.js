(() => {
    "use strict";
    const ar = document.documentElement.lang === "ar";
    const t = (en, arabic) => ar ? arabic : en;
    function feedback(form, message, error = false) {
        let status = form.querySelector("[data-form-feedback]");
        if (!status) {
            status = document.createElement("p");
            status.dataset.formFeedback = "";
            status.className = "form-feedback small w-100 mt-2 mb-0";
            status.setAttribute("role", "status");
            status.setAttribute("aria-live", "polite");
            form.append(status);
        }
        status.classList.toggle("text-danger", error);
        status.textContent = message;
    }
    const unknown = t("Result could not be confirmed. Review the record before retrying.", "تعذر تأكيد النتيجة. راجع السجل قبل إعادة المحاولة.");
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
        if ((submitter?.getAttribute("formmethod") || form.getAttribute("method") || "get").toLowerCase() !== "post") return;
        if ((submitter?.getAttribute("formtarget") || form.target || "_self") !== "_self") return;
        const url = new URL(submitter?.getAttribute("formaction") || form.action, location.href);
        if (url.origin !== location.origin) return;
        // Navigation controls do not represent saved business records.
        if (/\/(login|language|logout)\/?$/.test(url.pathname)) return;
        event.preventDefault();
        if (busy.has(form)) return;
        busy.add(form);
        let navigating = false;
        const controls = [...form.elements].filter(x => !x.disabled && (x.type === "submit" || x.type === "image"));
        try {
            const payload = new FormData(form, submitter || undefined);
            controls.forEach(x => x.disabled = true);
            feedback(form, t("Saving…", "جار الحفظ…"));
            const response = await fetch(url, {method:"POST", body:payload, credentials:"same-origin", headers:{"X-Atelier-Form":"1"}});
            const type = response.headers.get("content-type") || "";
            if (response.ok && !response.redirected && type.includes("application/json")) {
                const value = await response.json();
                if (value.saved === true && typeof value.destination === "string") {
                    const destination = new URL(value.destination, location.href);
                    if (destination.origin !== location.origin) throw Error("Unexpected destination");
                    feedback(form, t("Saved.", "تم الحفظ."));
                    location.assign(destination.href);
                    navigating = true;
                    return;
                }
            }
            clearSecrets(form);
            if (response.redirected) feedback(form, t("Your session may have expired. Sign in and review the record before retrying.", "قد تكون جلستك انتهت. سجل الدخول وراجع السجل قبل إعادة المحاولة."), true);
            else if (!response.ok) feedback(form, await describe(response) || unknown, true);
            else feedback(form, unknown, true);
        } catch {
            clearSecrets(form);
            feedback(form, unknown, true);
        } finally {
            if (!navigating) {
                controls.forEach(x => x.disabled = false);
                busy.delete(form);
            }
        }
    });
})();
