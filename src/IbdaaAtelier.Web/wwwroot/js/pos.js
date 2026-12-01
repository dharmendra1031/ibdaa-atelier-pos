(() => {
    "use strict";

    const shell = document.getElementById("posShell");
    if (!shell) return;

    const form = document.getElementById("posCheckoutForm");
    const cartView = document.getElementById("orderCart");
    const cartCount = document.getElementById("cartCount");
    const totalView = document.getElementById("cartTotal");
    const subtotalView = document.getElementById("cartSubtotal");
    const discountInput = document.getElementById("posDiscountAmount");
    const invoiceDialog = document.getElementById("findInvoiceDialog");
    const openInvoiceButton = document.getElementById("openFindInvoice");
    const backToNewBill = document.getElementById("closeInvoiceButton");
    const invoiceForm = document.getElementById("findInvoiceForm");
    const invoiceInput = document.getElementById("findInvoiceNumber");
    const invoiceButton = document.getElementById("findInvoiceButton");
    const invoiceMessage = document.getElementById("findInvoiceMessage");
    const newOrderCart = document.getElementById("newOrderCart");
    const boundInvoiceView = document.getElementById("boundInvoice");
    const invoiceNumberView = document.getElementById("nextOrderNumber");
    const customerSearch = document.getElementById("customerSearch");
    const customerResults = document.getElementById("customerResults");
    const customerLabel = document.getElementById("selectedCustomer");
    const customerMobileSearch = document.getElementById("customerMobileSearch");
    const message = document.getElementById("posMessage");
    const toast = document.getElementById("posToast");
    const toastText = document.getElementById("posToastText");
    const retryPrintButton = document.getElementById("retryInvoicePrint");
    const saveButton = document.getElementById("saveOrderButton");
    const clearCartButton = document.getElementById("clearCartButton");
    const unpaidButton = document.getElementById("posChooseUnpaid");
    const paidButton = document.getElementById("posChoosePaid");
    const paymentDialog = document.getElementById("posPaymentDialog");
    const paymentConfirm = document.getElementById("confirmPosPayment");
    const paymentError = document.getElementById("posPaymentError");
    const paymentAmount = document.getElementById("posPaymentAmount");
    const deliveryDate = document.getElementById("deliveryDate");
    const quickCustomerDialog = document.getElementById("quickCustomerDialog");
    const quickCustomerForm = document.getElementById("quickCustomerForm");
    const quickCustomerError = document.getElementById("quickCustomerError");
    const quickCustomerSave = document.getElementById("saveQuickCustomer");
    const dialog = document.getElementById("productDialog");
    const dialogFields = document.getElementById("dialogFields");
    const arabic = shell.dataset.arabic === "true";
    const token = form.querySelector('input[name="__RequestVerificationToken"]').value;
    const pendingKey = "ibdaa.pending-order-request";
    const cartKey = "ibdaa.current-cart";
    const checkoutKey = "ibdaa.pending-checkout";
    const lastSaleKey = "ibdaa.last-sale-message";
    const printJobKey = "ibdaa.pending-print-job";
    const printTerminalId = Number(shell.dataset.printTerminalId) || 0;
    let customerId = 0;
    let customerName = "";
    let customerMobile = "";
    let items = [];
    let selectedProduct = null;
    let editingIndex = -1;
    let saving = false;
    let completed = false;
    let requestId = 0;
    let customerAbort = null;
    let productAbort = null;
    let boundInvoiceId = 0;
    let boundInvoiceBalance = 0;
    let paidMode = false;
    let paymentMethod = "Cash";
    let savedOrder = null;
    let paymentRequestId = 0;
    let paymentPayload = null;
    let paymentBusy = false;
    let recoveryInvoiceNumber = "";
    let newInvoiceNumber = invoiceNumberView.textContent;
    let retryPrintOrderId = 0;
    let printNeedsReview = false;
    let lastSaleNotice = null;
    const text = (en, ar) => arabic ? ar : en;

    // Keep saved values in the measurement master's unit and round only on entry.
    function convertMeasurement(value, from, to, decimals = 2) {
        if (from === to) return value;
        const converted = from === "in" ? value * 2.54 : value / 2.54;
        return Number(converted.toFixed(decimals));
    }
    function measurementLimit(unit) {
        return unit === "in" ? 118.11 : 300;
    }

    try {
        requestId = Number(sessionStorage.getItem(pendingKey)) || 0;
        const pending = JSON.parse(sessionStorage.getItem(checkoutKey) || "null");
        if (pending && Number.isSafeInteger(pending.order?.orderId) && pending.order.orderId > 0) {
            savedOrder = pending.order;
            paymentRequestId = pending.requestId || 0;
            paymentPayload = pending.payload || null;
            completed = true;
            paidMode = true;
        } else if (pending?.previousNumber && pending.payload) {
            recoveryInvoiceNumber = pending.previousNumber;
            paymentRequestId = pending.requestId || 0;
            paymentPayload = pending.payload;
        }
        if (paymentPayload) {
            paymentMethod = paymentPayload.lines.length > 1 ? "Split" :
                paymentPayload.lines[0]?.method || "Cash";
        }
        const saved = JSON.parse(sessionStorage.getItem(cartKey) || "null");
        if (saved && Array.isArray(saved.items)) {
            items = saved.items;
            customerId = saved.customerId || 0;
            customerName = saved.customerName || "";
            customerMobile = saved.customerMobile || "";
            if (discountInput && saved.discountAmount !== undefined)
                discountInput.value = String(saved.discountAmount);
            if (saved.deliveryDate && saved.deliveryDate >= deliveryDate.min)
                deliveryDate.value = saved.deliveryDate;
            if (customerId) {
                customerLabel.textContent = text("Selected: ", "العميل: ") + customerName;
                customerSearch.value = customerName;
                customerMobileSearch.value = customerMobile;
            }
        }
    } catch { /* In-memory fallback when browser storage is unavailable. */ }

    const money = amount => Number(amount).toFixed(3) + " KWD";
    const notice = (value, error = false, popup = error) => {
        message.textContent = value;
        message.className = error ? "small text-danger mb-3" : "small text-secondary mb-3";
        if (!value) toast.hidden = true;
        else if (popup) {
            toastText.textContent = value;
            toast.classList.toggle("pos-toast-error", error);
            toast.setAttribute("role", error ? "alert" : "status");
            toast.hidden = false;
        }
    };
    document.getElementById("closePosToast").addEventListener("click", () => {
        toast.hidden = true;
    });
    retryPrintButton.addEventListener("click", async () => {
        if (!retryPrintOrderId || retryPrintButton.disabled) return;
        if (printNeedsReview && !window.confirm(text(
            "Check paper and the Windows print queue first. Retry only if nothing printed.",
            "تحقق من الورق وقائمة الطباعة أولاً. أعد المحاولة فقط إن لم تتم الطباعة."))) return;
        const tab = openPrintTab();
        retryPrintButton.disabled = true;
        const orderId = retryPrintOrderId;
        const result = await printInvoice(orderId, tab, printNeedsReview, printNeedsReview);
        if (result.printed) {
            retryPrintOrderId = 0;
            printNeedsReview = false;
            retryPrintButton.hidden = true;
            if (result.printJobId) {
                if (result.status === "Completed")
                    notice(text("Printer already accepted this invoice.", "قبلت الطابعة الفاتورة سابقاً."), false, true);
                else {
                    rememberPrintJob(result.printJobId, orderId);
                    void watchPrintJob(result.printJobId, orderId);
                }
            } else notice(text("Invoice PDF opened.", "تم فتح ملف الفاتورة."), false, true);
        } else notice(text("Print failed: ", "فشلت الطباعة: ") +
            (result.error || text("PDF tab was blocked.", "تم حظر تبويب PDF.")), true);
        retryPrintButton.disabled = false;
    });

    async function getJson(url, options = {}) {
        const response = await fetch(url, { credentials: "same-origin", ...options });
        const body = await response.json().catch(() => ({}));
        if (!response.ok) throw new Error(body.error || text("Request failed.", "تعذر إكمال الطلب."));
        return body;
    }

    function element(tag, className, value) {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (value !== undefined) node.textContent = value;
        return node;
    }

    function setBusy(button, busy, label) {
        if (busy) {
            button.dataset.idleLabel = button.textContent;
            const spinner = element("span", "spinner-border spinner-border-sm me-2");
            spinner.setAttribute("aria-hidden", "true");
            button.replaceChildren(spinner, document.createTextNode(label));
        } else if (button.dataset.idleLabel) {
            button.textContent = button.dataset.idleLabel;
        }
        button.disabled = busy;
        button.setAttribute("aria-busy", String(busy));
    }

    function persistCart() {
        try { sessionStorage.setItem(cartKey, JSON.stringify({
            items, customerId, customerName, customerMobile, deliveryDate: deliveryDate.value,
            discountAmount: discountInput?.value ?? "0"
        })); }
        catch { /* Keep the current in-memory order. */ }
    }

    const productPanel = document.getElementById("catalogueProducts");
    const servicePanel = document.getElementById("catalogueServices");
    const productSearch = document.getElementById("catalogSearch");
    const productsTab = document.getElementById("showProducts");
    const servicesTab = document.getElementById("showServices");

    function clearProductSearch() {
        const url = new URL(window.location.href);
        url.searchParams.delete("search");
        url.searchParams.delete("page");
        window.location.assign(url.pathname + url.search + url.hash);
    }

    productSearch?.addEventListener("input", () => {
        if (!productSearch.value && new URLSearchParams(window.location.search).has("search"))
            clearProductSearch();
    });

    function switchCatalogue(showServices) {
        productPanel.hidden = showServices;
        servicePanel.hidden = !showServices;
        productsTab.className = showServices ? "btn btn-outline-primary flex-fill" : "btn btn-primary flex-fill";
        servicesTab.className = showServices ? "btn btn-primary flex-fill" : "btn btn-outline-primary flex-fill";
        productsTab.setAttribute("aria-pressed", String(!showServices));
        servicesTab.setAttribute("aria-pressed", String(showServices));
    }
    productsTab.addEventListener("click", () => switchCatalogue(false));
    servicesTab.addEventListener("click", () => switchCatalogue(true));
    if (shell.dataset.showServices === "true") switchCatalogue(true);

    function showInvoice(invoice) {
        boundInvoiceId = invoice.orderId;
        boundInvoiceBalance = invoice.balance;
        invoiceNumberView.textContent = String(invoice.orderId);
        document.getElementById("invoiceNumberLabel").textContent = text("Invoice", "فاتورة");
        document.getElementById("boundInvoiceCustomer").textContent =
            arabic ? invoice.customerNameAr || invoice.customerName : invoice.customerName;
        document.getElementById("boundInvoiceMobile").textContent = invoice.customerMobile;
        document.getElementById("boundInvoiceDelivery").textContent =
            text("Delivery: ", "التسليم: ") + String(invoice.deliveryDate).split("-").reverse().join("-");
        document.getElementById("boundOrderStatus").textContent =
            text("Order: ", "الطلب: ") + invoice.status;
        document.getElementById("boundInvoiceStatus").textContent =
            invoice.status === "Cancelled" ? text("CANCELLED", "ملغى") :
            invoice.total <= 0 ? text("NO PAYMENT DUE", "لا يوجد مبلغ مستحق") :
            invoice.balance <= 0 ? text("PAID", "مدفوع") :
            invoice.paid > 0 ? text("PARTIALLY PAID", "مدفوع جزئياً") : text("UNPAID", "غير مدفوع");

        const lines = document.getElementById("boundInvoiceItems");
        lines.replaceChildren();
        invoice.items.forEach(line => {
            const row = element("div", "pos-cart-item");
            const name = element("div", "pos-cart-item-name");
            name.append(element("strong", "", arabic ? line.nameAr || line.name : line.name));
            if (line.sizeName || line.colorName)
                name.append(element("small", "d-block text-secondary", [line.sizeName, line.colorName].filter(Boolean).join(" · ")));
            row.append(name);
            row.append(element("span", "pos-cart-quantity", String(line.quantity)));
            row.append(element("span", "pos-cart-unit-price", money(line.unitPrice)));
            row.append(element("strong", "pos-cart-line-total", money(line.lineTotal)));
            row.append(element("span", "pos-cart-actions"));
            lines.append(row);
        });
        cartCount.textContent = String(invoice.items.length);
        document.getElementById("boundInvoiceSubtotal").textContent = money(invoice.subtotal);
        document.getElementById("boundInvoiceDiscountRow").hidden = invoice.discountAmount <= 0;
        document.getElementById("boundInvoiceDiscount").textContent = "-" + money(invoice.discountAmount);
        document.getElementById("boundInvoiceTotal").textContent = money(invoice.total);
        document.getElementById("boundInvoicePaid").textContent = money(invoice.paid);
        document.getElementById("boundInvoiceBalance").textContent = money(invoice.balance);

        const paymentRows = document.getElementById("posPreviousPaymentRows");
        paymentRows.replaceChildren();
        for (const payment of invoice.payments || []) {
            const row = element("div", "d-flex justify-content-between gap-2 border-bottom py-1");
            const details = element("span", "text-secondary",
                payment.date + " · " + (payment.method === "Card" ? "WAMD" : payment.method));
            if (payment.change > 0)
                details.append(element("small", "d-block",
                    text("Change: ", "الباقي: ") + money(payment.change)));
            row.append(details, element("strong", "text-nowrap", money(payment.amount)));
            paymentRows.append(row);
        }
        document.getElementById("posPreviousPayments").hidden = !paymentRows.childElementCount;
        const refundRows = document.getElementById("posPreviousRefundRows");
        refundRows.replaceChildren();
        for (const refund of invoice.refunds || []) {
            const row = element("div", "d-flex justify-content-between gap-2 border-bottom py-1");
            row.append(
                element("span", "text-secondary",
                    refund.date + " · " + (refund.method === "Card" ? "WAMD" : refund.method)),
                element("strong", "text-nowrap text-danger", "-" + money(refund.amount))
            );
            refundRows.append(row);
        }
        document.getElementById("posPreviousRefunds").hidden = !refundRows.childElementCount;

        const receive = document.getElementById("boundInvoicePayment");
        receive.hidden = (invoice.balance <= 0 && !paymentPayload) || invoice.status === "Cancelled";
        newOrderCart.hidden = true;
        boundInvoiceView.hidden = false;
        openInvoiceButton.hidden = true;
        backToNewBill.hidden = false;
        if (invoiceDialog.open) invoiceDialog.close();
        const url = new URL(window.location.href);
        url.searchParams.set("invoiceId", String(invoice.orderId));
        url.searchParams.delete("receive");
        window.history.replaceState(null, "", url.pathname + url.search + url.hash);
        window.requestAnimationFrame(updateCartOverflow);
        notice("");
    }

    openInvoiceButton.addEventListener("click", () => {
        if (saving || paymentBusy || savedOrder || paymentPayload) {
            notice(text("Finish the pending order payment first.", "أكمل دفع الطلب المعلق أولاً."), true);
            return;
        }
        invoiceMessage.textContent = "";
        invoiceMessage.className = "small text-secondary mt-2 mb-3";
        invoiceDialog.showModal();
        invoiceInput.focus();
        invoiceInput.select();
    });

    document.getElementById("cancelFindInvoice").addEventListener("click", () => {
        if (!invoiceButton.disabled) invoiceDialog.close();
    });
    invoiceDialog.addEventListener("cancel", event => {
        if (invoiceButton.disabled) event.preventDefault();
    });

    invoiceForm.addEventListener("submit", async event => {
        event.preventDefault();
        if (saving || paymentBusy || savedOrder || paymentPayload ||
            invoiceButton.disabled || !invoiceInput.reportValidity()) return;
        const number = invoiceInput.value.trim();
        if (!number) return;
        if (!boundInvoiceId && items.length && !window.confirm(text(
            "Open saved invoice? Your unsaved cart will be kept until you return.",
            "فتح فاتورة محفوظة؟ ستبقى السلة الحالية حتى تعود."))) return;

        invoiceMessage.textContent = "";
        invoiceMessage.className = "small text-secondary mt-2 mb-3";
        setBusy(invoiceButton, true, text("Finding...", "جار البحث..."));
        try {
            const invoice = await getJson(shell.dataset.invoiceUrl +
                "?number=" + encodeURIComponent(number));
            showInvoice(invoice);
            invoiceMessage.textContent = text("Saved invoice loaded (read-only).", "تم عرض الفاتورة المحفوظة للقراءة فقط.");
        } catch (error) {
            invoiceMessage.textContent = error.message;
            invoiceMessage.className = "small text-danger mt-2 mb-3";
        } finally {
            setBusy(invoiceButton, false);
        }
    });

    backToNewBill.addEventListener("click", () => {
        if (paymentBusy || paymentPayload) {
            notice(text("Finish the pending payment before leaving this invoice.",
                "أكمل الدفع المعلق قبل مغادرة الفاتورة."), true);
            return;
        }
        boundInvoiceId = 0;
        boundInvoiceBalance = 0;
        boundInvoiceView.hidden = true;
        document.getElementById("posPreviousPayments").hidden = true;
        document.getElementById("posPreviousRefunds").hidden = true;
        const url = new URL(window.location.href);
        url.searchParams.delete("invoiceId");
        url.searchParams.delete("receive");
        window.history.replaceState(null, "", url.pathname + url.search + url.hash);
        newOrderCart.hidden = false;
        openInvoiceButton.hidden = false;
        backToNewBill.hidden = true;
        invoiceNumberView.textContent = newInvoiceNumber;
        document.getElementById("invoiceNumberLabel").textContent = text("Next (est.)", "الرقم المتوقع");
        invoiceInput.value = "";
        invoiceMessage.textContent = "";
        invoiceMessage.className = "small text-secondary mt-2 mb-3";
        renderCart();
    });

    document.getElementById("printBoundInvoice").addEventListener("click", async event => {
        if (!boundInvoiceId || event.currentTarget.disabled) return;
        if (shell.dataset.openInvoicePdf !== "true" && !window.confirm(text(
            "Print another copy? Check the receipt paper and print queue first.",
            "طباعة نسخة أخرى؟ تحقق من الورق وقائمة الطباعة أولاً."))) return;

        const button = event.currentTarget;
        const orderId = boundInvoiceId;
        const tab = openPrintTab();
        setBusy(button, true, text("Printing...", "جار الطباعة..."));
        try {
            const result = await printInvoice(orderId, tab, true, true);
            if (!result.printed) {
                notice(text("Print failed: ", "فشلت الطباعة: ") +
                    (result.error || text("PDF tab was blocked.", "تم حظر تبويب PDF.")), true);
            } else if (result.printJobId) {
                rememberPrintJob(result.printJobId, orderId);
                void watchPrintJob(result.printJobId, orderId);
            } else {
                notice(text("Invoice PDF opened.", "تم فتح ملف الفاتورة."), false, true);
            }
        } finally {
            setBusy(button, false);
        }
    });

    const allItemsDialog = document.getElementById("cartItemsDialog");
    const allItemsContainer = document.getElementById("allCartItemsContainer");
    const viewAllItemsButton = document.getElementById("viewAllCartItems");
    const viewAllInvoiceButton = document.getElementById("viewAllInvoiceItems");
    const boundItemsView = document.getElementById("boundInvoiceItems");
    let expandedItems = null;
    let expandedParent = null;
    let expandedNext = null;

    function hiddenCartItems(list) {
        const bottom = list.getBoundingClientRect().bottom;
        return [...list.children].filter(row =>
            row.getBoundingClientRect().bottom > bottom + 2).length;
    }

    function updateCartOverflow() {
        if (allItemsDialog.open) return;
        const hiddenNew = items.length ? hiddenCartItems(cartView) : 0;
        const hiddenSaved = boundInvoiceId ? hiddenCartItems(boundItemsView) : 0;
        viewAllItemsButton.hidden = hiddenNew === 0;
        viewAllInvoiceButton.hidden = hiddenSaved === 0;
        document.getElementById("allCartItemCount").textContent = String(hiddenNew);
        document.getElementById("allInvoiceItemCount").textContent = String(hiddenSaved);
    }

    function showAllItems(list) {
        expandedItems = list;
        expandedParent = list.parentElement;
        expandedNext = list.nextSibling;
        allItemsContainer.append(list);
        allItemsDialog.showModal();
    }

    viewAllItemsButton.addEventListener("click", () => showAllItems(cartView));
    viewAllInvoiceButton.addEventListener("click", () => showAllItems(boundItemsView));
    document.getElementById("closeCartItemsDialog").addEventListener("click", () => allItemsDialog.close());
    allItemsDialog.addEventListener("close", () => {
        if (expandedItems && expandedParent) expandedParent.insertBefore(expandedItems, expandedNext);
        expandedItems = null;
        expandedParent = null;
        expandedNext = null;
        window.requestAnimationFrame(updateCartOverflow);
    });
    window.addEventListener("resize", () => window.requestAnimationFrame(updateCartOverflow));

    function renderCart() {
        cartView.replaceChildren();
        cartCount.textContent = String(items.length);
        if (items.length === 0) {
            cartView.append(element("p", "pos-empty-cart", customerId
                ? text("Tap a product or alteration to add it.", "اضغط على منتج أو خدمة تعديل لإضافتها.")
                : text("Choose a customer, then tap a product to add it.", "اختر العميل ثم اضغط على المنتج لإضافته.")));
        }
        items.forEach((line, index) => {
            const row = element("div", "pos-cart-item");
            const item = element("div", "pos-cart-item-name");
            item.append(element("strong", "", arabic ? line.nameAr || line.name : line.name));
            const details = [line.sizeName, line.colorName, ...line.measurementLabels].filter(Boolean).join(" · ");
            if (details) item.append(element("small", "d-block text-secondary", details));
            row.append(item);

            const quantity = element("div", "pos-cart-quantity");
            const decrease = element("button", "", "−");
            decrease.type = "button";
            decrease.setAttribute("aria-label", text("Decrease quantity", "تقليل الكمية"));
            decrease.disabled = saving || completed || line.quantity <= 1;
            decrease.addEventListener("click", () => {
                if (saving || completed || line.quantity <= 1) return;
                line.quantity--;
                renderCart();
            });
            const count = element("span", "", String(line.quantity));
            const increase = element("button", "", "+");
            increase.type = "button";
            increase.setAttribute("aria-label", text("Increase quantity", "زيادة الكمية"));
            increase.disabled = saving || completed || line.quantity >= 100;
            increase.addEventListener("click", () => {
                if (saving || completed || line.quantity >= 100) return;
                line.quantity++;
                renderCart();
            });
            quantity.append(decrease, count, increase);
            row.append(quantity);
            row.append(element("span", "pos-cart-unit-price", money(line.price)));
            row.append(element("strong", "pos-cart-line-total", money(line.price * line.quantity)));

            const actions = element("div", "pos-cart-actions");
            const edit = element("button", "btn btn-sm btn-outline-primary", text("Edit", "تعديل"));
            edit.type = "button";
            edit.addEventListener("click", () => {
                if (saving || completed) return;
                if (line.itemType === "Product") openProduct(line.itemId, index);
                else editService(index);
            });
            actions.append(edit);
            const remove = element("button", "btn btn-sm btn-outline-secondary", text("Remove", "حذف"));
            remove.type = "button";
            remove.addEventListener("click", () => {
                if (saving || completed) return;
                items.splice(index, 1);
                renderCart();
            });
            actions.append(remove);
            row.append(actions);
            cartView.append(row);
        });
        const subtotal = items.reduce((sum, line) => sum + line.price * line.quantity, 0);
        const discount = Number(discountInput?.value || 0);
        subtotalView.textContent = money(subtotal);
        totalView.textContent = money(Math.max(0, subtotal -
            (Number.isFinite(discount) && discount >= 0 ? discount : 0)));
        clearCartButton.disabled = saving || completed || items.length === 0;
        saveButton.disabled = saving || completed || !customerId || items.length === 0;
        persistCart();
        window.requestAnimationFrame(updateCartOverflow);
    }

    clearCartButton.addEventListener("click", () => {
        if (saving || completed || items.length === 0) return;
        items = [];
        renderCart();
    });

    deliveryDate.addEventListener("change", persistCart);
    discountInput?.addEventListener("input", renderCart);

    document.getElementById("openQuickCustomer").addEventListener("click", () => {
        if (saving || completed) return;
        if (customerId && items.length > 0 && !window.confirm(text(
            "Changing customer clears the cart. Continue?",
            "تغيير العميل يمسح عناصر الطلب. متابعة?"))) return;
        quickCustomerError.textContent = "";
        quickCustomerForm.reset();
        const typed = customerMobileSearch.value.trim() || customerSearch.value.trim();
        if (/^[+\d\s()-]{8,20}$/.test(typed))
            document.getElementById("quickCustomerMobile").value = typed;
        quickCustomerDialog.showModal();
        document.getElementById("quickCustomerName").focus();
    });

    quickCustomerForm.addEventListener("submit", async event => {
        event.preventDefault();
        if (saving || completed || !quickCustomerForm.reportValidity()) return;
        if (quickCustomerSave.disabled) return;
        setBusy(quickCustomerSave, true, text("Saving customer...", "جار حفظ العميل..."));
        quickCustomerError.textContent = "";
        try {
            const customer = await getJson(shell.dataset.customerCreateUrl, {
                method: "POST",
                headers: { RequestVerificationToken: token },
                body: new FormData(quickCustomerForm)
            });
            items = [];
            customerId = customer.customerId;
            customerName = arabic ? customer.nameAr || customer.name : customer.name;
            customerMobile = customer.mobile;
            customerSearch.value = customerName;
            customerMobileSearch.value = customer.mobile;
            customerLabel.textContent = text("Selected: ", "العميل: ") + customerName;
            customerResults.replaceChildren();
            quickCustomerDialog.close();
            renderCart();
            notice(text("Customer saved and selected.", "تم حفظ العميل واختياره."), false, true);
        } catch (error) {
            const detail = error instanceof TypeError
                ? text("Unable to confirm. Search by mobile before trying again.",
                    "تعذر التأكد من الحفظ. ابحث برقم الهاتف قبل المحاولة مجدداً.")
                : error.message;
            quickCustomerError.textContent = detail;
            notice(detail, true);
        } finally {
            setBusy(quickCustomerSave, false);
        }
    });

    let activeCustomerIndex = -1;

    function clearCustomerResults() {
        customerResults.replaceChildren();
        customerResults.removeAttribute("role");
        activeCustomerIndex = -1;
        for (const input of [customerSearch, customerMobileSearch]) {
            input.setAttribute("aria-expanded", "false");
            input.removeAttribute("aria-activedescendant");
        }
    }

    function focusCustomerOption(input, index) {
        const options = [...customerResults.querySelectorAll('[role="option"]')];
        if (!options.length) return;
        activeCustomerIndex = (index + options.length) % options.length;
        options.forEach((option, i) => {
            option.setAttribute("aria-selected", String(i === activeCustomerIndex));
        });
        input.setAttribute("aria-activedescendant", options[activeCustomerIndex].id);
        options[activeCustomerIndex].scrollIntoView({ block: "nearest" });
    }

    for (const input of [customerSearch, customerMobileSearch]) {
        input.addEventListener("keydown", event => {
            const options = [...customerResults.querySelectorAll('[role="option"]')];
            if (event.key === "Escape" && customerResults.children.length) {
                event.preventDefault();
                clearCustomerResults();
            } else if (options.length && (event.key === "ArrowDown" || event.key === "ArrowUp")) {
                event.preventDefault();
                const direction = event.key === "ArrowDown" ? 1 : -1;
                focusCustomerOption(input, activeCustomerIndex < 0
                    ? (direction > 0 ? 0 : options.length - 1)
                    : activeCustomerIndex + direction);
            } else if (event.key === "Enter" && activeCustomerIndex >= 0 && options.length) {
                event.preventDefault();
                options[activeCustomerIndex].click();
            }
        });
    }

    async function searchCustomers(input) {
        if (saving || completed) return;
        if (customerId && items.length > 0) {
            if (!window.confirm(text("Changing customer clears the cart. Continue?",
                "تغيير العميل يمسح عناصر الطلب. متابعة؟"))) {
                customerSearch.value = customerName;
                customerMobileSearch.value = customerMobile;
                return;
            }
            items = [];
            renderCart();
        }
        customerId = 0;
        customerName = "";
        customerMobile = "";
        if (input === customerSearch) customerMobileSearch.value = "";
        else customerSearch.value = "";
        persistCart();
        customerLabel.textContent = text("No customer selected", "لم يتم اختيار عميل");
        saveButton.disabled = true;
        clearCustomerResults();
        customerAbort?.abort();
        const search = input.value.trim();
        if (search.length < 2) return;
        customerResults.append(element("div", "list-group-item text-secondary",
            text("Searching customers...", "جار البحث عن العملاء...")));
        const controller = new AbortController();
        customerAbort = controller;
        try {
            const customers = await getJson(shell.dataset.customerUrl + "?search=" + encodeURIComponent(search),
                { signal: controller.signal });
            if (controller.signal.aborted) return;
            clearCustomerResults();
            if (customers.length > 0) {
                customerResults.setAttribute("role", "listbox");
                input.setAttribute("aria-expanded", "true");
            }
            if (customers.length === 0)
                customerResults.append(element("div", "list-group-item text-secondary",
                    text("No customer found. Use New customer.", "لم يتم العثور على عميل. أضف عميلاً جديداً.")));
            customers.forEach(customer => {
                const name = arabic ? (customer.nameAr || customer.name) : customer.name;
                const row = element("button", "list-group-item list-group-item-action",
                    name + " · " + customer.mobile);
                row.type = "button";
                row.id = "customerOption_" + customer.customerId;
                row.setAttribute("role", "option");
                row.setAttribute("aria-selected", "false");
                row.addEventListener("click", () => {
                    if (saving || completed) return;
                    customerId = customer.customerId;
                    customerName = name;
                    customerMobile = customer.mobile;
                    customerSearch.value = name;
                    customerMobileSearch.value = customer.mobile;
                    customerLabel.textContent = text("Selected: ", "العميل: ") + customerName;
                    persistCart();
                    customerAbort?.abort();
                    clearCustomerResults();
                    renderCart();
                    notice("");
                });
                customerResults.append(row);
            });
        } catch (error) {
            if (error.name !== "AbortError") {
                clearCustomerResults();
                notice(error.message, true);
            }
        }
    }

    customerSearch.addEventListener("input", () => searchCustomers(customerSearch));
    customerMobileSearch.addEventListener("input", () => searchCustomers(customerMobileSearch));

    async function openProduct(productId, index = -1) {
        if (saving || completed) return;
        if (boundInvoiceId) {
            notice(text("Close the saved invoice before adding items.", "أغلق الفاتورة المحفوظة قبل إضافة عناصر."), true);
            return;
        }
        if (index < 0 && items.length >= 30) {
            notice(text("One order supports up to 30 items. Save this order first.",
                "الحد الأقصى للطلب ٣٠ عنصراً. احفظ الطلب أولاً."), true);
            return;
        }
        if (!customerId) {
            notice(text("Select a customer before adding an item.", "اختر العميل أولاً."), true);
            customerSearch.focus();
            return;
        }
        productAbort?.abort();
        const controller = new AbortController();
        productAbort = controller;
        const productTile = [...document.querySelectorAll(".pos-product")]
            .find(button => button.dataset.productId === String(productId));
        productTile?.setAttribute("aria-busy", "true");
        productTile?.classList.add("is-loading");
        notice(text("Loading product...", "جار تحميل المنتج..."));
        try {
            const product = await getJson(shell.dataset.productUrl + "?id=" + encodeURIComponent(productId),
                { signal: controller.signal });
            if (controller.signal.aborted) return;
            selectedProduct = product;
            editingIndex = index;
            const current = index >= 0 ? items[index] : null;
            document.getElementById("addProductButton").textContent =
                current ? text("Update item", "تحديث العنصر") : text("Add to order", "إضافة للطلب");
            document.getElementById("dialogTitle").textContent = arabic ? product.nameAr || product.name : product.name;
            dialogFields.replaceChildren();
            const description = arabic ? product.descriptionAr || product.description : product.description || product.descriptionAr;
            if (description) dialogFields.append(element("p", "text-secondary", description));
            const price = element("p", "fw-semibold", Number(product.price).toFixed(3) + " KWD");
            if (Number(product.regularPrice) > Number(product.price))
                price.append(" · ", element("s", "text-secondary", Number(product.regularPrice).toFixed(3) + " KWD"));
            dialogFields.append(price);

            if (Array.isArray(product.images) && product.images.length) {
                const gallery = element("div", "pos-dialog-gallery mb-3");
                const preview = element("img", "pos-dialog-image");
                preview.src = product.images[0];
                preview.alt = arabic ? product.nameAr || product.name : product.name;
                preview.width = 400;
                preview.height = 480;
                gallery.append(preview);
                if (product.images.length > 1) {
                    const thumbnails = element("div", "pos-dialog-thumbnails");
                    product.images.forEach((url, index) => {
                        const button = element("button", "pos-dialog-thumbnail");
                        button.type = "button";
                        button.setAttribute("aria-label", text("View image ", "عرض الصورة ") + (index + 1));
                        if (index === 0) button.classList.add("active");
                        const thumb = element("img", "");
                        thumb.src = url;
                        thumb.alt = "";
                        thumb.loading = "lazy";
                        button.append(thumb);
                        button.addEventListener("click", () => {
                            preview.src = url;
                            thumbnails.querySelector(".active")?.classList.remove("active");
                            button.classList.add("active");
                        });
                        thumbnails.append(button);
                    });
                    gallery.append(thumbnails);
                }
                dialogFields.append(gallery);
            }

            const formGrid = element("div", "pos-dialog-form-grid");
            const quantityField = element("div", "pos-dialog-field");
            const quantityLabel = element("label", "form-label", text("Quantity", "الكمية"));
            const quantity = element("input", "form-control");
            quantity.type = "number"; quantity.min = "1"; quantity.max = "100";
            quantity.value = String(current?.quantity ?? 1); quantity.id = "posQuantity"; quantity.required = true;
            quantityLabel.htmlFor = quantity.id;
            quantityField.append(quantityLabel, quantity);
            formGrid.append(quantityField);

            if (product.sizes.length) {
                const sizeField = element("div", "pos-dialog-field");
                const label = element("label", "form-label", text("Size", "المقاس"));
                label.htmlFor = "posSize";
                const select = element("select", "form-select");
                select.id = "posSize";
                select.required = true;
                select.append(new Option(text("Select a size", "اختر المقاس"), ""));
                product.sizes.forEach(size => select.append(new Option(size.name, String(size.sizeId))));
                if (current?.sizeId) select.value = String(current.sizeId);
                sizeField.append(label, select);
                formGrid.append(sizeField);
            }

            if (product.colors.length) {
                const colorField = element("div", "pos-dialog-field");
                const label = element("label", "form-label", text("Color", "اللون"));
                label.htmlFor = "posColor";
                const select = element("select", "form-select");
                select.id = "posColor"; select.required = true;
                select.append(new Option(text("Select a color", "اختر اللون"), ""));
                product.colors.forEach(color => select.append(new Option(
                    arabic ? color.name : color.nameEn || color.name, String(color.colorId))));
                if (current?.colorId) select.value = String(current.colorId);
                colorField.append(label, select);
                formGrid.append(colorField);
            }

            const sizeGuide = element("p", "small text-secondary");
            const updateSizeGuide = () => {
                const selectedSizeId = Number(formGrid.querySelector("#posSize")?.value);
                const values = product.chart.filter(value => value.sizeId === selectedSizeId)
                    .map(value => {
                        const definition = product.measurements.find(field => field.measurementId === value.measurementId);
                        return definition ? definition.name + ": " + value.value + " " + definition.unit : "";
                    }).filter(Boolean);
                sizeGuide.textContent = values.length ? text("Size guide: ", "دليل المقاسات: ") + values.join(" · ") : "";
            };
            formGrid.querySelector("#posSize")?.addEventListener("change", updateSizeGuide);
            if (product.sizeGuide?.columns?.length && product.sizeGuide?.rows?.length) {
                const guide = element("details", "mb-2");
                guide.append(element("summary", "fw-semibold", text("Size guide", "دليل المقاسات")));
                const table = element("table", "table table-sm table-bordered mt-2");
                const head = element("thead", "");
                const heading = element("tr", "");
                heading.append(element("th", "", text("Measurement", "القياس")));
                product.sizeGuide.columns.forEach(name => heading.append(element("th", "", name)));
                head.append(heading);
                const body = element("tbody", "");
                product.sizeGuide.rows.forEach(row => {
                    const tr = element("tr", "");
                    tr.append(element("th", "", arabic ? row.label_ar || row.label_en : row.label_en || row.label_ar));
                    (row.values || []).forEach(value => tr.append(element("td", "", value)));
                    body.append(tr);
                });
                table.append(head, body);
                const wrapper = element("div", "table-responsive");
                wrapper.append(table);
                guide.append(wrapper);
                dialogFields.append(guide);
            }

            const measurementSummary = element("p", "small text-secondary mb-1");
            measurementSummary.setAttribute("role", "status");
            const updateMeasurementSummary = () => {
                const required = [...formGrid.querySelectorAll("[data-measurement-id]")]
                    .filter(input => input.required);
                const complete = required.filter(input => input.value.trim() !== "" && input.checkValidity()).length;
                measurementSummary.textContent = text("Required measurements: ", "القياسات المطلوبة: ") +
                    complete + " / " + required.length;
            };
            product.measurements.forEach(measurement => {
                const field = element("div", "pos-dialog-field");
                const label = element("label", "form-label",
                    (arabic ? measurement.nameAr || measurement.name : measurement.name) +
                    (measurement.inputType === "number" ? " (" + measurement.unit + ")" : ""));
                const input = element("input", "form-control");
                input.type = measurement.inputType === "text" ? "text" : "number";
                const convertible = input.type === "number" && ["cm", "in"].includes(measurement.unit);
                if (input.type === "number") {
                    input.min = convertible ? "0.01" : "0";
                    input.max = convertible ? String(measurementLimit(measurement.unit)) : "9999999.99";
                    input.step = ".01";
                } else input.maxLength = 500;
                input.required = measurement.isRequired;
                input.dataset.measurementId = String(measurement.measurementId);
                input.dataset.inputType = measurement.inputType;
                input.dataset.label = measurement.name;
                input.id = "measurement_" + measurement.measurementId;
                const previous = current?.measurements?.find(value => value.measurementId === measurement.measurementId);
                if (previous) input.value = String(previous.textValue ?? previous.value ?? "");
                label.htmlFor = input.id;
                field.append(label);
                if (convertible) {
                    const unitChoice = element("select", "form-select");
                    unitChoice.setAttribute("aria-label", label.textContent + " " + text("entry unit", "وحدة الإدخال"));
                    unitChoice.append(new Option("cm", "cm"), new Option("in", "in"));
                    unitChoice.value = measurement.unit;
                    input.dataset.canonicalValue = previous?.value == null ? "" : String(previous.value);
                    input.dataset.canonicalUnit = measurement.unit;
                    input.dataset.entryUnit = measurement.unit;
                    const list = element("datalist", "");
                    list.id = "measurement_suggestions_" + measurement.measurementId;
                    input.setAttribute("list", list.id);
                    const refreshSuggestions = () => {
                        list.replaceChildren();
                        const values = [...new Set(product.chart
                            .filter(v => v.measurementId === measurement.measurementId)
                            .map(v => convertMeasurement(v.value, measurement.unit, unitChoice.value))
                            .filter(v => v > 0 && v <= measurementLimit(unitChoice.value)))].sort((a, b) => a - b);
                        values.forEach(value => list.append(new Option(String(value))));
                    };
                    const refreshValidity = () => {
                        const raw = input.value;
                        const canonical = Number(input.dataset.canonicalValue);
                        const valid = raw === "" || (canonical > 0 &&
                            canonical <= measurementLimit(measurement.unit) && Number(raw) > 0 &&
                            Number(raw) <= Number(input.max));
                        input.setCustomValidity(valid ? "" : text("Enter a positive measurement up to 300 cm (118.11 in).", "أدخل قياسًا موجبًا حتى 300 سم (118.11 بوصة)."));
                        updateMeasurementSummary();
                    };
                    input.addEventListener("input", () => {
                        input.step = ".01";
                        input.min = "0.01";
                        input.max = String(measurementLimit(unitChoice.value));
                        input.dataset.canonicalValue = input.value === "" ? "" :
                            String(convertMeasurement(Number(input.value), unitChoice.value, measurement.unit));
                        refreshValidity();
                    });
                    unitChoice.addEventListener("change", () => {
                        // Keep the original canonical value when only the display unit changes.
                        const canonical = input.dataset.canonicalValue;
                        input.dataset.entryUnit = unitChoice.value;
                        input.min = "0.0001";
                        input.max = unitChoice.value === "in" ? "118.1102" : "300";
                        input.step = "any";
                        input.value = canonical === "" ? "" :
                            String(convertMeasurement(Number(canonical), measurement.unit, unitChoice.value, 4));
                        label.textContent = (arabic ? measurement.nameAr || measurement.name : measurement.name) +
                            " (" + unitChoice.value + ")" + (measurement.isRequired ? " *" : "");
                        refreshSuggestions();
                        refreshValidity();
                    });
                    const entry = element("div", "input-group");
                    entry.append(input, unitChoice);
                    field.append(entry, list);
                    refreshSuggestions();
                } else {
                    field.append(input);
                    input.addEventListener("input", updateMeasurementSummary);
                }
                if (measurement.isRequired) label.textContent += " *";
                formGrid.append(field);
            });
            dialogFields.append(formGrid);
            if (product.measurements.length) dialogFields.append(measurementSummary);
            dialogFields.append(sizeGuide);
            updateSizeGuide();
            updateMeasurementSummary();

            const notesLabel = element("label", "form-label mt-2", text("Instructions", "ملاحظات"));
            const notes = element("textarea", "form-control");
            notes.id = "posNotes"; notes.maxLength = 1000; notes.rows = 2;
            notes.value = current?.notes ?? "";
            notesLabel.htmlFor = notes.id;
            dialogFields.append(notesLabel, notes);
            document.getElementById("productDialogBody").scrollTop = 0;
            notice("");
            dialog.showModal();
        } catch (error) {
            if (error.name !== "AbortError") notice(error.message, true);
        } finally {
            productTile?.removeAttribute("aria-busy");
            productTile?.classList.remove("is-loading");
        }
    }

    document.querySelectorAll(".pos-product").forEach(button =>
        button.addEventListener("click", () => openProduct(button.dataset.productId)));

    function editService(index) {
        const line = items[index];
        if (!line || saving || completed) return;
        productAbort?.abort();
        selectedProduct = null;
        editingIndex = index;
        document.getElementById("dialogTitle").textContent = arabic ? line.nameAr || line.name : line.name;
        document.getElementById("addProductButton").textContent = text("Update item", "تحديث العنصر");
        dialogFields.replaceChildren();
        const quantityLabel = element("label", "form-label", text("Quantity", "الكمية"));
        const quantity = element("input", "form-control mb-3");
        quantity.type = "number"; quantity.min = "1"; quantity.max = "100";
        quantity.value = String(line.quantity); quantity.id = "posQuantity"; quantity.required = true;
        quantityLabel.htmlFor = quantity.id;
        const notesLabel = element("label", "form-label", text("Instructions", "ملاحظات"));
        const notes = element("textarea", "form-control");
        notes.id = "posNotes"; notes.maxLength = 1000; notes.rows = 2;
        notes.value = line.notes ?? "";
        notesLabel.htmlFor = notes.id;
        dialogFields.append(quantityLabel, quantity, notesLabel, notes);
        document.getElementById("productDialogBody").scrollTop = 0;
        dialog.showModal();
    }

    document.getElementById("cancelProductButton").addEventListener("click", () => dialog.close());
    document.getElementById("addProductButton").addEventListener("click", () => {
        if (!customerId || saving || completed) return;
        if (editingIndex >= 0 && items[editingIndex]?.itemType === "Service") {
            const quantity = dialogFields.querySelector("#posQuantity");
            if (!quantity.checkValidity()) { quantity.reportValidity(); return; }
            items[editingIndex] = {
                ...items[editingIndex], quantity: Number(quantity.value),
                notes: dialogFields.querySelector("#posNotes").value
            };
            editingIndex = -1;
            dialog.close();
            renderCart();
            return;
        }
        if (!selectedProduct) return;
        const quantity = dialogFields.querySelector("#posQuantity");
        const size = dialogFields.querySelector("#posSize");
        const color = dialogFields.querySelector("#posColor");
        const fields = [...dialogFields.querySelectorAll("[data-measurement-id]")];
        fields.filter(field => field.dataset.inputType === "text")
            .forEach(field => { field.value = field.value.trim(); });
        if (![quantity, size, color, ...fields].filter(Boolean).every(field => field.checkValidity())) {
            [quantity, size, color, ...fields].filter(Boolean).find(field => !field.checkValidity())?.reportValidity();
            return;
        }
        const measurements = fields.filter(field => field.value !== "").map(field => ({
            measurementId: Number(field.dataset.measurementId),
            value: field.dataset.inputType === "text" ? null :
                Number(field.dataset.canonicalValue ?? field.value),
            textValue: field.dataset.inputType === "text" ? field.value.trim() : null
        }));
        const nextItem = {
            itemType: "Product", itemId: selectedProduct.productId,
            name: selectedProduct.name, nameAr: selectedProduct.nameAr,
            price: Number(selectedProduct.price), quantity: Number(quantity.value),
            sizeId: size ? Number(size.value) : null,
            sizeName: size ? size.selectedOptions[0].textContent : "",
            colorId: color ? Number(color.value) : null,
            colorName: color ? color.selectedOptions[0].textContent : "",
            notes: dialogFields.querySelector("#posNotes").value,
            measurements,
            measurementLabels: fields.filter(field => field.value !== "").map(field =>
                field.dataset.label + ": " + field.value +
                    (field.dataset.entryUnit ? " " + field.dataset.entryUnit : ""))
        };
        if (editingIndex >= 0) items[editingIndex] = nextItem;
        else items.push(nextItem);
        editingIndex = -1;
        dialog.close();
        renderCart();
        notice("");
        if (new URLSearchParams(window.location.search).get("search")?.trim())
            clearProductSearch();
    });

    document.querySelectorAll(".pos-service").forEach(button => button.addEventListener("click", () => {
        if (saving || completed) return;
        if (boundInvoiceId) {
            notice(text("Close the saved invoice before adding items.", "أغلق الفاتورة المحفوظة قبل إضافة عناصر."), true);
            return;
        }
        if (items.length >= 30) {
            notice(text("One order supports up to 30 items. Save this order first.",
                "الحد الأقصى للطلب ٣٠ عنصراً. احفظ الطلب أولاً."), true);
            return;
        }
        if (!customerId) {
            notice(text("Select a customer before adding an item.", "اختر العميل أولاً."), true);
            customerSearch.focus();
            return;
        }
        items.push({
            itemType: "Service", itemId: Number(button.dataset.serviceId),
            name: button.dataset.name, nameAr: button.dataset.nameAr,
            price: Number(button.dataset.price), quantity: 1,
            sizeId: null, sizeName: "", notes: "", measurements: [], measurementLabels: []
        });
        renderCart();
        notice("");
    }));

    async function reserveRequest() {
        if (requestId > 0) return requestId;
        const data = await getJson(shell.dataset.reserveUrl, {
            method: "POST",
            headers: { RequestVerificationToken: token }
        });
        requestId = data.requestId;
        if (Number.isSafeInteger(data.nextInvoiceNumber) && data.nextInvoiceNumber > 0) {
            newInvoiceNumber = String(data.nextInvoiceNumber);
            invoiceNumberView.textContent = newInvoiceNumber;
        }
        try { sessionStorage.setItem(pendingKey, String(requestId)); } catch { /* In-memory fallback. */ }
        return requestId;
    }

    function orderTotal() {
        const subtotal = items.reduce((sum, line) => sum + line.price * line.quantity, 0);
        return Math.round((subtotal - Number(discountInput?.value || 0)) * 1000);
    }

    function validateOrder() {
        const date = deliveryDate.value;
        if (!customerId || items.length < 1 || !date) {
            throw new Error(text("Select a customer, delivery date and at least one item.",
                "اختر العميل وتاريخ التسليم وأضف عنصراً."));
        }
        const subtotal = items.reduce((sum, line) => sum + line.price * line.quantity, 0);
        const discountAmount = Number(discountInput?.value || 0);
        if (discountInput && (!discountInput.checkValidity() || !Number.isFinite(discountAmount) ||
            (discountInput.value.trim() !== "" &&
                !/^(\d+(\.\d{1,3})?|\.\d{1,3})$/.test(discountInput.value.trim())) ||
            discountAmount > subtotal)) {
            throw new Error(text("Discount must be between zero and the subtotal with up to three decimals.",
                "يجب أن يكون الخصم بين الصفر والمجموع الفرعي وبحد أقصى ثلاث منازل عشرية."));
        }
        return { date, discountAmount };
    }

    function rememberCheckout() {
        try {
            if (savedOrder || paymentPayload) {
                sessionStorage.setItem(checkoutKey, JSON.stringify({
                    order: savedOrder, previousNumber: boundInvoiceId ? invoiceNumberView.textContent : null,
                    requestId: paymentRequestId, payload: paymentPayload
                }));
            }
        } catch { /* The current request remains available in memory. */ }
    }

    async function saveOrder() {
        if (savedOrder) return savedOrder;
        if (saving || completed || boundInvoiceId) throw new Error("An order is already being saved.");
        const { date, discountAmount } = validateOrder();
        saving = true;
        clearCartButton.disabled = true;
        setBusy(saveButton, true, text("Processing order...", "جار معالجة الطلب..."));
        notice(text("Saving order...", "جار حفظ الطلب..."));
        try {
            const id = await reserveRequest();
            const data = await getJson(shell.dataset.saveUrl, {
                method: "POST",
                headers: { "Content-Type": "application/json", RequestVerificationToken: token },
                body: JSON.stringify({
                    requestId: id, customerId, deliveryDate: date, discountAmount,
                    items: items.map(line => ({
                        itemType: line.itemType, itemId: line.itemId,
                        sizeId: line.sizeId, colorId: line.colorId, quantity: line.quantity,
                        notes: line.notes, measurements: line.measurements
                    }))
                })
            });
            savedOrder = data;
            completed = true;
            invoiceNumberView.textContent = String(data.orderId);
            if (discountInput) discountInput.disabled = true;
            try { sessionStorage.removeItem(pendingKey); } catch { /* In-memory fallback. */ }
            rememberCheckout();
            return data;
        } finally {
            saving = false;
            setBusy(saveButton, false);
            saveButton.disabled = completed || !customerId || items.length === 0;
            clearCartButton.disabled = completed || items.length === 0;
        }
    }

    function openPrintTab() {
        if (shell.dataset.openInvoicePdf !== "true") return null;
        const tab = window.open("", "_blank");
        if (tab) {
            tab.document.title = "Preparing invoice";
            tab.document.body.textContent = text("Preparing RDLC invoice...", "جار تجهيز الفاتورة...");
        }
        return tab;
    }

    async function printInvoice(orderId, tab, reprint = false, confirmMissing = false) {
        const pdfUrl = shell.dataset.printUrl + "?id=" + encodeURIComponent(orderId) + "&paper=80mm";
        if (shell.dataset.openInvoicePdf === "true") {
            if (!tab || tab.closed) return { printed: false };
            tab.location.replace(pdfUrl);
            return { printed: true };
        }

        try {
            if (!Number.isSafeInteger(printTerminalId) || printTerminalId <= 0)
                throw new Error(text("Pair this cashier PC from Shop Settings before direct printing.",
                    "اربط جهاز الكاشير من إعدادات المتجر قبل الطباعة المباشرة."));
            const job = await getJson(shell.dataset.directPrintUrl + "?id=" +
                encodeURIComponent(orderId) + "&terminalId=" + printTerminalId +
                (reprint ? "&reprint=true" : "") +
                (confirmMissing ? "&confirmMissing=true" : ""), {
                method: "POST",
                headers: { RequestVerificationToken: token }
            });
            return { printed: true, printJobId: job.printJobId, status: job.status };
        } catch (error) {
            return { printed: false, error: error.message };
        }
    }

    function rememberPrintJob(printJobId, orderId) {
        try { sessionStorage.setItem(printJobKey, JSON.stringify({ printJobId, orderId })); }
        catch { /* Print job remains queued on the server. */ }
    }

    function clearPrintJob() {
        try { sessionStorage.removeItem(printJobKey); }
        catch { /* Storage unavailable. */ }
    }

    async function watchPrintJob(printJobId, orderId) {
        for (let attempt = 0; attempt < 45; attempt++) {
            try {
                const result = await getJson(shell.dataset.printStatusUrl +
                    "?jobId=" + encodeURIComponent(printJobId));
                if (result.status === "Completed") {
                    clearPrintJob();
                    notice(text("Printer accepted invoice #", "قبلت الطابعة الفاتورة رقم ") +
                        orderId + text(". Check the receipt.", ". تحقق من الإيصال."), false, true);
                    return;
                }
                if (result.status === "Failed") {
                    clearPrintJob();
                    retryPrintOrderId = orderId;
                    printNeedsReview = false;
                    retryPrintButton.hidden = false;
                    notice(text("Invoice saved. Printer failed: ", "تم حفظ الفاتورة. فشلت الطباعة: ") +
                        (result.error || text("Check the printer.", "تحقق من الطابعة.")), true);
                    return;
                }
                if (result.status === "NeedsReview") {
                    clearPrintJob();
                    retryPrintOrderId = orderId;
                    printNeedsReview = true;
                    retryPrintButton.hidden = false;
                    notice(text("Print status uncertain. Check paper and the Windows print queue before Retry print.",
                        "حالة الطباعة غير مؤكدة. تحقق من الورق وقائمة الطباعة قبل إعادة المحاولة."), true);
                    return;
                }
                if (attempt === 0)
                    notice(text("Invoice saved. Waiting for cashier printer...",
                        "تم حفظ الفاتورة. في انتظار طابعة الكاشير..."), false, true);
            } catch (error) {
                notice(text("Cannot check printer status: ", "تعذر التحقق من حالة الطابعة: ") + error.message, true);
                return;
            }
            await new Promise(resolve => setTimeout(resolve, 3000));
        }
        notice(text("Invoice saved; print job is still pending. Do not print again until checked.",
            "تم حفظ الفاتورة، والطباعة لا تزال معلقة. تحقق قبل الإعادة."), true);
    }

    async function finishSale(orderId, tab, savedMessage, isPrevious = false,
        reprint = false, replayed = false) {
        if (replayed && tab && !tab.closed) tab.close();
        const printResult = replayed ? { printed: true } : await printInvoice(orderId, tab, reprint);
        const printFailed = !printResult.printed;
        retryPrintOrderId = printFailed ? orderId : 0;
        printNeedsReview = false;
        retryPrintButton.hidden = !printFailed;
        const status = savedMessage + (printFailed
            ? text(" · Print failed: ", " · فشلت الطباعة: ") +
              (printResult.error || text("PDF tab was blocked.", "تم حظر تبويب PDF.")) +
              text(" Open this invoice from Orders to retry.", " افتح هذه الفاتورة من الطلبات لإعادة المحاولة.")
            : printResult.printJobId
                ? text(" · Print job queued.", " · تم وضع الفاتورة في قائمة الطباعة.")
                : "");
        if (printResult.printJobId && printResult.status !== "Completed")
            rememberPrintJob(printResult.printJobId, orderId);
        try {
            sessionStorage.removeItem(checkoutKey);
            if (!isPrevious) {
                sessionStorage.removeItem(pendingKey);
                sessionStorage.removeItem(cartKey);
            }
            sessionStorage.setItem(lastSaleKey, JSON.stringify({ status, printFailed, orderId }));
        } catch { /* No financial change depends on browser storage. */ }
        window.location.reload();
    }

    function setPaidMode(paid) {
        paidMode = paid;
        unpaidButton.className = paid ? "btn btn-outline-primary" : "btn btn-primary";
        paidButton.className = paid ? "btn btn-primary" : "btn btn-outline-primary";
        unpaidButton.setAttribute("aria-pressed", String(!paid));
        paidButton.setAttribute("aria-pressed", String(paid));
        saveButton.hidden = paid;
        unpaidButton.disabled = completed || saving || paymentBusy;
    }

    const paymentInputs = ["posPaymentAmount", "posSplitCash",
        "posSplitKnet", "posSplitWamd", "posSplitCashReceived"]
        .map(id => document.getElementById(id));

    function parseMills(value, required = false) {
        const raw = String(value || "").trim();
        if (!raw && !required) return 0;
        if (!/^\d+(\.\d{1,3})?$/.test(raw)) throw new Error(text(
            "Enter a valid KWD amount (up to three decimals).",
            "أدخل مبلغاً صحيحاً بالدينار الكويتي حتى ثلاث منازل عشرية."));
        const [whole, fraction = ""] = raw.split(".");
        const mills = Number(whole) * 1000 + Number(fraction.padEnd(3, "0"));
        if (!Number.isSafeInteger(mills)) throw new Error("Payment amount is too large.");
        return mills;
    }

    function paymentDue() {
        return Math.round(Number(boundInvoiceId ? boundInvoiceBalance :
            savedOrder ? savedOrder.total : orderTotal() / 1000) * 1000);
    }

    function paymentLines() {
        const due = paymentDue();
        const lines = [];
        const add = (method, amount, received = "") => {
            const mills = parseMills(amount);
            const tendered = method === "Cash" && received.trim()
                ? parseMills(received) : mills;
            if (tendered < mills) throw new Error(text(
                "Cash received must be at least the cash payment amount.",
                "يجب أن يكون النقد المستلم مساوياً أو أكبر من مبلغ الدفع النقدي."));
            if (mills > 0) lines.push({
                method, amount: mills / 1000,
                ...(method === "Cash" ? { tendered: tendered / 1000 } : {})
            });
            else if (method === "Cash" && tendered > 0)
                throw new Error("Enter the cash payment amount.");
        };
        if (paymentMethod === "Split") {
            add("Cash", document.getElementById("posSplitCash").value,
                document.getElementById("posSplitCashReceived").value);
            add("KNET", document.getElementById("posSplitKnet").value);
            add("Card", document.getElementById("posSplitWamd").value);
            if (lines.length < 2) throw new Error(text(
                "Enter amounts in at least two payment methods.",
                "أدخل مبالغ في طريقتي دفع على الأقل."));
        } else if (paymentMethod === "Cash") {
            const received = parseMills(paymentAmount.value);
            const applied = Math.min(due, received);
            add("Cash", (applied / 1000).toFixed(3), paymentAmount.value);
        } else {
            add(paymentMethod, paymentAmount.value);
        }
        const total = lines.reduce((sum, line) => sum + Math.round(line.amount * 1000), 0);
        if (total <= 0 || total > due) throw new Error(text(
            "Payment must be greater than zero and cannot exceed the balance.",
            "يجب أن يكون الدفع أكبر من صفر ولا يتجاوز الرصيد."));
        const cash = lines.find(line => line.method === "Cash");
        const change = cash ? Math.round((cash.tendered - cash.amount) * 1000) : 0;
        return { lines, total, change, due };
    }

    function updatePaymentPreview() {
        const due = paymentDue();
        document.getElementById("posPaymentDue").textContent = money(due / 1000);
        let total = 0;
        let change = 0;
        let error = "";
        try {
            const result = paymentPayload
                ? { total: paymentPayload.lines.reduce((sum, line) => sum + Math.round(line.amount * 1000), 0),
                    change: Math.round(paymentPayload.lines.reduce((sum, line) =>
                        sum + (line.method === "Cash" ? (line.tendered - line.amount) : 0), 0) * 1000) }
                : paymentLines();
            total = result.total;
            change = result.change;
        } catch (exception) {
            if (paymentInputs.some(input => input.value.trim())) error = exception.message;
        }
        document.getElementById("posPaymentEntered").textContent = money(total / 1000);
        document.getElementById("posPaymentRemaining").textContent = money(Math.max(0, due - total) / 1000);
        document.getElementById("posPaymentChange").textContent = money(change / 1000);
        paymentError.textContent = paymentPayload ? text(
            "Retrying the original payment request to prevent duplicates.",
            "تتم إعادة محاولة طلب الدفع نفسه لمنع التكرار.") : error;
        paymentConfirm.disabled = paymentBusy || (total <= 0 && !paymentPayload) || !!error;
    }

    function setPaymentMethod(method) {
        if (paymentBusy || (paymentPayload && method !== paymentMethod)) return;
        paymentMethod = method;
        document.querySelectorAll("[data-pos-method]").forEach(button => {
            const active = button.dataset.posMethod === method;
            button.className = active ? "btn btn-primary" : "btn btn-outline-primary";
            button.setAttribute("aria-pressed", String(active));
        });
        document.getElementById("posSinglePayment").hidden = method === "Split";
        document.getElementById("posSplitPayment").hidden = method !== "Split";
        document.getElementById("posPaymentAmountLabel").textContent = method === "Cash"
            ? text("Cash Received (KWD)", "النقد المستلم (د.ك)")
            : text("Payment Amount (KWD)", "مبلغ الدفع (د.ك)");
        updatePaymentPreview();
        if (method === "Cash" && paymentDialog.open && !paymentPayload) {
            paymentAmount.focus();
            paymentAmount.select();
        }
    }

    async function openPaymentDialog() {
        if (saving || paymentBusy || (!boundInvoiceId && completed && !savedOrder)) return;
        if (boundInvoiceId && !paymentPayload) {
            const currentId = boundInvoiceId;
            const receive = document.getElementById("boundInvoicePayment");
            if (receive.disabled) return;
            setBusy(receive, true, text("Checking balance...", "جار التحقق من الرصيد..."));
            try {
                const invoice = await getJson(shell.dataset.invoiceUrl +
                    "?number=" + encodeURIComponent(currentId));
                if (boundInvoiceId !== currentId) return;
                showInvoice(invoice);
                if (invoice.status === "Cancelled" || invoice.balance <= 0) {
                    notice(text("Invoice has no outstanding balance.", "لا يوجد رصيد مستحق لهذه الفاتورة."), true);
                    return;
                }
            } catch (error) {
                notice(text("Could not refresh invoice balance: ", "تعذر تحديث رصيد الفاتورة: ") +
                    error.message, true);
                return;
            } finally {
                setBusy(receive, false);
            }
        }
        if (!boundInvoiceId && !savedOrder) {
            try { validateOrder(); } catch (error) { notice(error.message, true); return; }
        }
        if (boundInvoiceId && boundInvoiceBalance <= 0 && !paymentPayload) return;
        if (!boundInvoiceId && paymentDue() <= 0) {
            notice(text("No payment is due. Use UNPAID to save this order.",
                "لا يوجد مبلغ مستحق. احفظ الفاتورة دون دفع."), true);
            return;
        }
        if (!paymentPayload) {
            paymentMethod = "Cash";
            paymentInputs.forEach(input => { input.value = ""; input.disabled = false; });
            paymentAmount.value = (paymentDue() / 1000).toFixed(3);
        } else paymentInputs.forEach(input => { input.disabled = true; });
        setPaymentMethod(paymentMethod);
        document.getElementById("posPaymentTitle").textContent = boundInvoiceId
            ? text("Receive Balance", "تحصيل المتبقي") : text("Collect Payment", "تحصيل الدفع");
        updatePaymentPreview();
        paymentDialog.showModal();
        if (paymentMethod === "Cash" && !paymentPayload) {
            paymentAmount.focus();
            paymentAmount.select();
        }
    }

    unpaidButton.addEventListener("click", () => {
        if (completed || paymentBusy) return;
        setPaidMode(false);
    });
    paidButton.addEventListener("click", () => {
        setPaidMode(true);
        openPaymentDialog();
    });
    document.getElementById("boundInvoicePayment").addEventListener("click", openPaymentDialog);
    document.getElementById("closePaymentDialog").addEventListener("click", () => {
        if (!paymentBusy) paymentDialog.close();
    });
    paymentDialog.addEventListener("cancel", event => {
        if (paymentBusy) event.preventDefault();
    });
    paymentDialog.addEventListener("close", () => {
        if (!savedOrder && !paymentPayload && !boundInvoiceId) setPaidMode(false);
    });
    document.querySelectorAll("[data-pos-method]").forEach(button =>
        button.addEventListener("click", () => setPaymentMethod(button.dataset.posMethod)));
    paymentInputs.forEach(input => input.addEventListener("input", updatePaymentPreview));

    paymentConfirm.addEventListener("click", async () => {
        if (paymentBusy || paymentConfirm.disabled) return;
        let lines;
        try { lines = paymentPayload?.lines ?? paymentLines().lines; }
        catch (error) { paymentError.textContent = error.message; return; }

        const tab = openPrintTab();
        paymentBusy = true;
        setBusy(paymentConfirm, true, text("Processing payment...", "جار حفظ الدفعة..."));
        paymentError.textContent = "";
        try {
            const order = boundInvoiceId ? { orderId: boundInvoiceId } : await saveOrder();
            if (!paymentPayload) {
                if (!paymentRequestId) {
                    const prepared = await getJson(shell.dataset.paymentPrepareUrl, {
                        method: "POST",
                        headers: { "Content-Type": "application/json", RequestVerificationToken: token },
                        body: JSON.stringify(order.orderId)
                    });
                    paymentRequestId = prepared.requestId;
                    rememberCheckout();
                }
                paymentPayload = { requestId: paymentRequestId, orderId: order.orderId, lines };
                rememberCheckout();
            }
            const result = await getJson(shell.dataset.paymentRecordUrl, {
                method: "POST",
                headers: { "Content-Type": "application/json", RequestVerificationToken: token },
                body: JSON.stringify(paymentPayload)
            });
            paymentDialog.close();
            await finishSale(order.orderId, tab, order.orderId + " · " +
                text(result.balance > 0 ? "Partially paid" : "Paid",
                    result.balance > 0 ? "مدفوع جزئياً" : "مدفوع"),
                !!boundInvoiceId, !!boundInvoiceId && !result.replayed, result.replayed);
        } catch (error) {
            if (tab && !tab.closed) tab.close();
            paymentError.textContent = error instanceof TypeError
                ? text("Unable to confirm. Retry Confirm Payment without changing amounts.",
                    "تعذر التأكد من الدفع. أعد المحاولة بنفس المبالغ.")
                : error.message;
            notice(paymentError.textContent, true);
        } finally {
            paymentBusy = false;
            setBusy(paymentConfirm, false);
            updatePaymentPreview();
        }
    });

    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (paidMode || saving || completed || boundInvoiceId) return;
        try { validateOrder(); } catch (error) { notice(error.message, true); return; }
        const tab = openPrintTab();
        try {
            const order = await saveOrder();
            await finishSale(order.orderId, tab, text("Saved unpaid order: ", "تم حفظ طلب غير مدفوع: ") +
                order.orderId);
        } catch (error) {
            if (tab && !tab.closed) tab.close();
            notice(error instanceof TypeError
                ? text("Save status could not be confirmed. Retry Save safely; do not start a new order.",
                    "تعذر التأكد من الحفظ. أعد المحاولة بأمان ولا تبدأ طلباً جديداً.")
                : error.message, true);
        }
    });

    setPaidMode(paidMode);
    if (savedOrder) {
        invoiceNumberView.textContent = String(savedOrder.orderId);
        document.getElementById("invoiceNumberLabel").textContent = text("Invoice", "فاتورة");
        notice(text("Payment pending for ", "الدفع معلق للفاتورة ") +
            savedOrder.orderId + text(". Click PAID to retry.", ". اضغط PAID لإعادة المحاولة."), true);
    } else if (recoveryInvoiceNumber) {
        invoiceInput.value = recoveryInvoiceNumber;
        getJson(shell.dataset.invoiceUrl + "?number=" + encodeURIComponent(recoveryInvoiceNumber))
            .then(invoice => {
                showInvoice(invoice);
                notice(text("Previous payment needs confirmation. Use Receive Balance to retry safely.",
                    "يحتاج الدفع السابق إلى تأكيد. أعد المحاولة من تحصيل المتبقي."), true);
            })
            .catch(error => notice(error.message, true));
    } else {
        try {
            const savedStatus = sessionStorage.getItem(lastSaleKey);
            if (savedStatus) {
                sessionStorage.removeItem(lastSaleKey);
                const { status, printFailed, orderId } = JSON.parse(savedStatus);
                retryPrintOrderId = printFailed ? orderId : 0;
                retryPrintButton.hidden = !printFailed;
                notice(status, printFailed, true);
                lastSaleNotice = { status, printFailed, orderId };
            }
        } catch { /* Storage unavailable. */ }
    }
    renderCart();
    try {
        const pendingPrint = JSON.parse(sessionStorage.getItem(printJobKey) || "null");
        if (pendingPrint && Number.isSafeInteger(pendingPrint.printJobId) &&
            Number.isSafeInteger(pendingPrint.orderId) && pendingPrint.printJobId > 0)
            void watchPrintJob(pendingPrint.printJobId, pendingPrint.orderId);
    } catch { /* Print job can be checked from the server if browser storage is unavailable. */ }

    // Orders links open their invoice and reuse the normal POS payment dialog.
    const linkedInvoiceId = shell.dataset.openInvoiceId;
    if (/^[1-9][0-9]*$/.test(linkedInvoiceId || "")) {
        if (savedOrder || paymentPayload || recoveryInvoiceNumber) {
            notice(text("Finish the pending payment before opening another invoice.",
                "أكمل الدفع المعلق قبل فتح فاتورة أخرى."), true);
        } else {
            getJson(shell.dataset.invoiceUrl + "?number=" + encodeURIComponent(linkedInvoiceId))
                .then(invoice => {
                    showInvoice(invoice);
                    if (lastSaleNotice?.orderId === invoice.orderId)
                        notice(lastSaleNotice.status, lastSaleNotice.printFailed, true);
                    if (shell.dataset.openInvoicePayment === "true" &&
                        invoice.balance > 0 && invoice.status !== "Cancelled")
                        openPaymentDialog();
                })
                .catch(error => notice(error.message, true));
        }
    }
})();
