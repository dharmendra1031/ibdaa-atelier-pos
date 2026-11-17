(() => {
    const arabic = document.documentElement.lang === "ar";

    document.querySelectorAll("form[data-form-feedback]").forEach(form => {
        const save = form.querySelector('button[type="submit"]');
        if (!save) return;

        const originalLabel = save.textContent;

        form.querySelectorAll("[data-password-toggle]").forEach(button => {
            const field = document.getElementById(button.getAttribute("aria-controls"));
            if (!field) return;

            button.addEventListener("click", () => {
                const showing = field.type === "password";
                field.type = showing ? "text" : "password";
                button.setAttribute("aria-pressed", String(showing));
                button.textContent = showing
                    ? (arabic ? "إخفاء" : "Hide")
                    : (arabic ? "إظهار" : "Show");
            });
        });

        form.addEventListener("submit", event => {
            if (event.defaultPrevented || !form.reportValidity()) return;
            if (save.disabled) {
                event.preventDefault();
                return;
            }

            if (form.hasAttribute("data-confirm-access")) {
                const role = form.elements.namedItem("Role")?.value;
                const active = String(form.elements.namedItem("IsActive")?.checked);
                if ((role !== form.dataset.originalRole || active !== form.dataset.originalActive) &&
                    !window.confirm(arabic
                        ? "تأكيد تغيير دور المستخدم أو حالة الحساب؟"
                        : "Confirm changing this user's role or account status?")) {
                    event.preventDefault();
                    return;
                }
            }

            if (form.hasAttribute("data-confirm-reset") &&
                !window.confirm(arabic
                    ? "تأكيد تغيير كلمة المرور وإنهاء جميع الجلسات الحالية؟"
                    : "Reset the password and sign out all existing sessions?")) {
                event.preventDefault();
                return;
            }

            save.disabled = true;
            save.setAttribute("aria-busy", "true");
            save.textContent = arabic ? "جار الحفظ..." : "Saving...";
        });

        window.addEventListener("pageshow", () => {
            save.disabled = false;
            save.removeAttribute("aria-busy");
            save.textContent = originalLabel;
        });
    });
})();
