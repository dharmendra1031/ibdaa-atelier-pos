document.querySelectorAll(".image-upload-input").forEach(input => {
    const preview = input.parentElement.querySelector(".image-preview");
    if (!preview) return;

    let previewUrl;
    input.addEventListener("change", () => {
        if (previewUrl) URL.revokeObjectURL(previewUrl);
        const file = input.files?.[0];
        preview.hidden = !file;
        if (!file) {
            preview.removeAttribute("src");
            return;
        }

        previewUrl = URL.createObjectURL(file);
        preview.src = previewUrl;
    });
    window.addEventListener("pagehide", () => {
        if (previewUrl) URL.revokeObjectURL(previewUrl);
    }, { once: true });
});

// Confirm irreversible photo deletion before posting the existing form.
document.querySelectorAll(".image-delete-form").forEach(form => {
    form.addEventListener("submit", event => {
        const message = document.documentElement.lang === "ar"
            ? "هل تريد حذف هذه الصورة؟ لا يمكن التراجع عن ذلك."
            : "Remove this photograph? This cannot be undone.";
        if (!window.confirm(message)) event.preventDefault();
    });
});

document.querySelectorAll("form[data-busy-submit]").forEach(form => {
    const button = form.querySelector('button[type="submit"]');
    if (!button) return;
    const originalLabel = button.textContent;
    form.addEventListener("submit", event => {
        if (event.defaultPrevented || !form.reportValidity()) return;
        if (button.disabled) {
            event.preventDefault();
            return;
        }
        button.disabled = true;
        button.setAttribute("aria-busy", "true");
        button.textContent = document.documentElement.lang === "ar" ? "جار المعالجة..." : "Processing...";
    });
    window.addEventListener("pageshow", () => {
        button.disabled = false;
        button.removeAttribute("aria-busy");
        button.textContent = originalLabel;
    });
});
