(() => {
    const form = document.getElementById("cashExpenseForm");
    if (form) {
        const requestId = document.getElementById("expenseRequestId");
        const submit = document.getElementById("saveCashExpense");
        const error = document.getElementById("expenseError");
        let submitting = false;

        form.addEventListener("submit", async event => {
            if (submitting) {
                event.preventDefault();
                return;
            }
            if (!form.reportValidity()) {
                event.preventDefault();
                return;
            }
            if (requestId.value) {
                submitting = true;
                submit.disabled = true;
                return;
            }

            event.preventDefault();
            submit.disabled = true;
            error.hidden = true;
            try {
                const response = await fetch(form.dataset.reserveUrl, {
                    method: "POST",
                    body: new FormData(form)
                });
                const result = await response.json().catch(() => ({}));
                if (!response.ok || !Number.isSafeInteger(result.requestId) || result.requestId <= 0)
                    throw new Error(result.error || "Unable to prepare this expense. Please retry.");

                requestId.value = String(result.requestId);
                submit.disabled = false;
                form.requestSubmit(submit);
            } catch (exception) {
                error.textContent = exception.message;
                error.hidden = false;
                submit.disabled = false;
            }
        });

        window.addEventListener("pageshow", () => {
            submitting = false;
            submit.disabled = false;
        });
    }

    const closeForm = document.getElementById("closeRegisterForm");
    const countedCash = document.getElementById("countedCash");
    const difference = document.getElementById("registerDifference");
    function updateDifference() {
        if (!countedCash || !difference) return;
        const counted = Number(countedCash.value);
        if (!countedCash.value || !Number.isFinite(counted)) {
            difference.hidden = true;
            return;
        }
        const expected = Number(difference.dataset.expected);
        const variance = counted - expected;
        const ar = document.documentElement.lang === "ar";
        const status = variance < 0 ? (ar ? "عجز" : "Short") :
            variance > 0 ? (ar ? "زيادة" : "Over") : (ar ? "مطابق" : "Matched");
        difference.textContent = (ar ? "الفرق: " : "Difference: ") +
            Math.abs(variance).toFixed(3) + " KWD · " + status;
        difference.hidden = false;
    }
    countedCash?.addEventListener("input", updateDifference);
    const closeReviewDialog = document.getElementById("registerCloseReview");
    const closeButton = closeForm?.querySelector('button[type="submit"]');
    const closeButtonLabel = closeButton?.textContent;
    let closeConfirmed = false;

    closeForm?.addEventListener("submit", event => {
        if (!closeForm.reportValidity()) {
            event.preventDefault();
            closeConfirmed = false;
            return;
        }
        if (closeConfirmed) {
            closeConfirmed = false;
            closeButton.disabled = true;
            closeButton.setAttribute("aria-busy", "true");
            closeButton.textContent = document.documentElement.lang === "ar"
                ? "جار الإغلاق..." : "Closing...";
            return;
        }
        event.preventDefault();
        updateDifference();
        const expected = Number(difference.dataset.expected);
        const counted = Number(countedCash.value);
        document.getElementById("registerReviewExpected").textContent =
            expected.toFixed(3) + " KWD";
        document.getElementById("registerReviewCounted").textContent =
            counted.toFixed(3) + " KWD";
        document.getElementById("registerReviewDifference").textContent =
            difference.textContent;
        closeReviewDialog.showModal();
    });

    document.getElementById("cancelRegisterClose")?.addEventListener("click",
        () => closeReviewDialog.close());
    document.getElementById("confirmRegisterClose")?.addEventListener("click", () => {
        closeReviewDialog.close();
        closeConfirmed = true;
        closeForm.requestSubmit(closeButton);
    });
    window.addEventListener("pageshow", () => {
        closeConfirmed = false;
        if (!closeButton) return;
        closeButton.disabled = false;
        closeButton.removeAttribute("aria-busy");
        closeButton.textContent = closeButtonLabel;
    });
})();
