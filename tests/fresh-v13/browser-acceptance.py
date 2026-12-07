"""Real Chromium acceptance, using disposable test sessions and synthetic business writes at the end."""
import http.cookiejar
import os
from pathlib import Path
from datetime import date, timedelta
from urllib.parse import urlencode

from playwright.sync_api import sync_playwright, expect

BASE = "https://127.0.0.1:5443"
out = Path(os.environ["IBDAA_BROWSER_OUTPUT"])
out.mkdir(parents=True, exist_ok=True)
cookie_file = os.environ["IBDAA_BOOKING_COOKIE_FILE"]

def context(browser, suffix="", width=1440, height=1000):
    jar = http.cookiejar.MozillaCookieJar(cookie_file + suffix)
    jar.load(ignore_discard=True, ignore_expires=True)
    ctx = browser.new_context(ignore_https_errors=True, viewport={"width": width, "height": height})
    ctx.add_cookies([{"name": c.name, "value": c.value, "domain": c.domain,
                      "path": c.path, "secure": c.secure} for c in jar])
    return ctx

def goto(page, path):
    response = page.goto(BASE + path, wait_until="domcontentloaded")
    assert response is not None and response.status == 200, "Page unavailable: " + path

def capture(page, filename):
    page.screenshot(path=str(out / filename), full_page=True, animations="disabled")

with sync_playwright() as pw:
    browser = pw.chromium.launch()
    owner = context(browser, ".owner")
    page = owner.new_page()
    goto(page, "/FreshAuth/Workspace")
    expect(page.locator("[data-dashboard-orders=true]")).to_be_visible()
    expect(page.locator("[data-delivery-alerts=true]")).to_be_visible()
    capture(page, "01-owner-dashboard.png")
    goto(page,"/FreshAuth/Products/ShopSetup")
    expect(page.locator("[data-guided-setup]")).to_have_count(0)
    expect(page.locator('[data-setup="confirm"]')).to_have_count(0)
    expect(page.locator('[data-setup="store"]')).to_be_visible()
    expect(page.locator('[data-setup="terminal"]')).to_be_visible()
    capture(page,"29-guided-shop-setup.png")
    goto(page,"/FreshAuth/Products/DeliverySettings")
    expect(page.locator("form[data-country]")).to_have_count(6)
    expect(page.locator("#working-day-count")).to_contain_text("working days per week")
    original_holidays=page.locator("#holidays").input_value()
    page.locator("#holiday-picker").fill("2028-12-31")
    page.locator("#add-holiday").click()
    assert "2028-12-31" in page.locator("#holidays").input_value()
    page.locator("#holiday-picker").fill("2028-12-31")
    page.locator("#add-holiday").click()
    assert page.locator("#holidays").input_value().count("2028-12-31")==1
    page.locator("#holidays").fill(original_holidays) # Do not change the shared test calendar.
    capture(page,"30-delivery-settings.png")
    print("SIMPLIFIED SETTINGS BROWSER PASS: no checklist or global confirmation, six countries, working week and unique holiday entry.")
    goto(page,"/FreshAuth/Tailors/Index")
    expect(page.locator("[data-capacity-dashboard=true]")).to_be_visible()
    expect(page.locator("[data-capacity-category]").first).to_be_visible()
    capture(page,"31-production-capacity.png")
    page.locator("[data-add-tailor=true]").click()
    expect(page.locator('form[data-staff=create] input[name=role]')).to_have_value("5")
    goto(page,"/FreshAuth/Tailors/Index")
    page.locator('tr[data-tailor-active="true"] a').first.click()
    expect(page.locator("#daily-hours")).to_be_visible()
    page.locator("#leave-picker").fill("2028-12-30")
    page.locator("#add-leave").click()
    assert "2028-12-30" in page.locator('textarea[name=leave]').input_value()
    capture(page,"32-tailor-skills.png")
    print("TAILOR UI PASS: dashboard, dedicated add tailor, working hours and leave entry.")

    goto(page, "/FreshAuth/Products/Index?search=IBD-WEB-001")
    page.get_by_role("link", name="IBD-WEB-001", exact=True).click()
    expect(page.locator("[data-product-setup=true]")).to_be_visible()
    detail_url=page.url
    page.locator('a[href*="/Products/AddMeasurement?"]').click()
    expect(page.locator("#Unit")).to_be_visible()
    expect(page.locator("#Choices")).to_be_hidden()
    page.locator("#InputType").select_option("2")
    expect(page.locator("#Unit")).to_be_hidden()
    expect(page.locator("#Choices")).to_be_hidden()
    page.locator("#InputType").select_option("3")
    expect(page.locator("#Choices")).to_be_visible()
    expect(page.locator("#Unit")).to_have_value("")
    capture(page,"33-measurement-selection.png")
    page.locator("#InputType").select_option("1")
    expect(page.locator("#Unit")).to_have_value("cm")
    expect(page.locator("#Choices")).to_be_hidden()
    page.goto(detail_url)
    page.locator('a[href*="/Products/AddOption?"]').click()
    expect(page.locator("#HexCode")).to_be_hidden()
    page.locator("#OptionType").select_option("2")
    expect(page.locator("#HexCode")).to_be_visible()
    page.locator("#colour-picker").fill("#123abc")
    page.locator("#colour-picker").dispatch_event("input")
    expect(page.locator("#HexCode")).to_have_value("#123ABC")
    page.locator("#OptionType").select_option("1")
    expect(page.locator("#HexCode")).to_have_value("")
    page.goto(detail_url)
    print("PRODUCT CONFIGURATION UI PASS: guided product detail, dynamic numeric/text/selection, size/colour and colour picker; original catalogue unchanged.")
    page.locator('a[href*="/Products/Gallery?"]').click()
    imgs = page.locator('img[src*="/Products/GalleryImage?"]')
    assert imgs.count() > 0, "Original gallery is empty"
    for img in imgs.all():
        img.scroll_into_view_if_needed()
        expect(img).to_be_visible()
        img.evaluate("(img) => img.decode()")
        assert img.evaluate("(img) => img.naturalWidth > 0"), "Original image failed to decode"
    capture(page, "02-original-gallery.png")
    assert page.locator("[data-draft-image-upload]").count()==0, "Original gallery must remain immutable"
    # Use a tiny synthetic WebP generated by Chromium, not a client's original photograph.
    import base64
    sample=base64.b64decode(page.evaluate("""() => {
        const canvas=document.createElement('canvas');canvas.width=8;canvas.height=8;
        const ctx=canvas.getContext('2d');ctx.fillStyle='#19488f';ctx.fillRect(0,0,8,8);
        return canvas.toDataURL('image/webp').split(',')[1];
    }"""))
    assert sample[:4]==b'RIFF' and sample[8:12]==b'WEBP'
    goto(page,"/FreshAuth/Products/Index?search=CI-MADE")
    page.get_by_role("link",name="CI-MADE",exact=True).click()
    page.locator('a[href*="/Products/Gallery?"]').click()
    expect(page.locator("[data-draft-image-upload=true]")).to_be_visible()
    upload_url=page.url
    page.locator("#draft-image").set_input_files({"name":"bad.webp","mimeType":"image/webp","buffer":b'not a webp'})
    with page.expect_response(lambda r: "/UploadDraftImage" in r.url and r.request.method=="POST") as rejected:
        page.get_by_role("button",name="Upload image").click()
    assert rejected.value.status==400, "Invalid image accepted"
    page.goto(upload_url)
    page.locator("#draft-image").set_input_files({"name":"ci-upload.webp","mimeType":"image/webp","buffer":sample})
    with page.expect_response(lambda r: "/UploadDraftImage" in r.url and r.request.method=="POST") as accepted:
        page.get_by_role("button",name="Upload image").click()
    assert accepted.value.status==302, "Valid image POST failed: HTTP "+str(accepted.value.status)
    page.wait_for_url(upload_url)
    uploaded=page.locator('img[src*="/Products/GalleryImage?"]')
    expect(uploaded).to_have_count(1)
    uploaded.first.evaluate("(img)=>img.decode()")
    assert uploaded.first.evaluate("(img)=>img.naturalWidth>0"), "Uploaded image failed decode"
    expect(page.locator("[data-image-id]").first).to_contain_text("Draft")
    capture(page,"34-draft-image-upload.png")
    print("DRAFT IMAGE BROWSER PASS: validated WebP upload, decoded preview, inactive draft and original gallery protected.")
    product_mobile=context(browser,".owner",width=390,height=844)
    mobile_product=product_mobile.new_page()
    goto(mobile_product,"/FreshAuth/Workspace")
    mobile_product.locator('form[action*="/FreshAuth/SetLanguage"] button[value="ar-KW"]').first.click()
    expect(mobile_product.locator("html")).to_have_attribute("dir","rtl")
    goto(mobile_product,detail_url.removeprefix(BASE))
    expect(mobile_product.locator("[data-product-setup=true]")).to_be_visible()
    mobile_product.locator('a[href*="/Products/AddMeasurement?"]').click()
    mobile_product.locator("#InputType").select_option("3")
    expect(mobile_product.locator("#Choices")).to_be_visible()
    expect(mobile_product.locator("#Unit")).to_be_hidden()
    assert mobile_product.evaluate("document.documentElement.scrollWidth <= window.innerWidth + 2"), "Measurement mobile overflow"
    capture(mobile_product,"35-measurements-arabic-mobile.png")
    product_mobile.close()
    print("PRODUCT RTL MOBILE PASS: guided setup and dynamic selection measurement on Arabic mobile.")

    cashier = context(browser)
    pos = cashier.new_page()
    errors = []
    pos.on("pageerror", lambda exc: errors.append(str(exc)))
    goto(pos, "/FreshAuth/Pos/Booking")
    expect(pos.locator("#catalogue-page")).to_contain_text("Page 1")
    expect(pos.locator("#pos-category-buttons button").first).to_be_visible()
    pos.locator("#product-search").fill("CI-SERVICE")
    pos.locator("#product-search").press("Enter")
    expect(pos.locator("#product-grid button")).to_have_count(1)
    expect(pos.locator("#product-grid")).to_contain_text("CI-SERVICE")
    pos.locator("#product-grid button").click()
    expect(pos.locator("#item-fields input[id^=measurement-]").first).to_be_visible()
    pos.locator("#item-fields input[id^=measurement-]").first.fill("100.25")
    expect(pos.locator("#add-line")).to_be_enabled()
    pos.locator("#add-line").click()
    expect(pos.locator("#cart-lines tr")).to_have_count(1)
    expect(pos.locator("#cart-total")).to_have_text("5.125")
    pos.locator("#customer-search").fill("96598760001")
    pos.locator("#find-customer").click()
    expect(pos.locator("#customer-results [role=option]")).to_have_count(1)
    pos.locator("#customer-search").press("ArrowDown")
    pos.locator("#customer-search").press("Enter")
    expect(pos.locator("#selected-customer-mobile")).to_contain_text("98760001")
    expect(pos.locator("#preview-delivery")).to_be_enabled()
    expect(pos.locator("#book-submit")).to_be_disabled()
    capture(pos, "03-pos-cart.png")
    pos.locator("#product-search").fill("CI-READY")
    pos.locator("#find-product").click()
    expect(pos.locator("#product-grid")).to_contain_text("CI-READY")
    expect(pos.locator("#cart-total")).to_have_text("5.125")
    assert not errors, "POS JavaScript error"
    pos.locator("#customer-search").fill("98760002")
    expect(pos.locator("#customer-results [role=option]")).to_have_count(1)
    pos.once("dialog", lambda d: d.dismiss())
    pos.locator("#customer-results [role=option]").click()
    expect(pos.locator("#selected-customer-mobile")).to_contain_text("98760001")
    expect(pos.locator("#cart-total")).to_have_text("5.125")
    pos.once("dialog", lambda d: d.accept())
    pos.locator("#customer-results [role=option]").click()
    expect(pos.locator("#selected-customer-mobile")).to_contain_text("98760002")
    expect(pos.locator("#cart-total")).to_have_text("0.000")
    pos.set_viewport_size({"width":1366,"height":768})
    assert pos.locator(".fresh-product-scroll").evaluate("(e)=>getComputedStyle(e).overflowY==='auto'")
    assert pos.locator(".fresh-pos-cart-panel").evaluate("(e)=>getComputedStyle(e).overflowY!=='auto'&&e.getBoundingClientRect().bottom<=innerHeight+2")
    assert pos.evaluate("document.documentElement.scrollHeight<=innerHeight+2"), "Whole POS page scrolls at counter resolution"
    capture(pos,"37-pos-fixed-cart.png")
    print("CUSTOMER SEARCH AND FIXED CART PASS: keyboard, selected customer, cancel/confirm reassignment and 1366x768 layout.")

    invoice = Path(cookie_file + ".invoice").read_text().strip()
    goto(pos, "/FreshAuth/Pos/Payment?" + urlencode({"invoice": invoice}))
    pos.locator('a[href*="/Pos/Receipt?id="]').click()
    expect(pos.locator("[data-receipt-total]")).to_have_text("61.500")
    expect(pos.locator("[data-receipt-balance]")).to_have_text("0.000")
    capture(pos, "04-customer-receipt.png")

    # Read-only browser acceptance against records committed by the HTTP suite.
    goto(page, "/FreshAuth/Customers/Index?" + urlencode({"search": "96598760001"}))
    expect(page.locator("tbody tr").filter(has_text="98760001")).to_have_count(1)
    capture(page, "07-customer-register.png")
    goto(page, "/FreshAuth/Pos/Orders?" + urlencode({"search": invoice}))
    expect(page.locator("[data-order-register=true]")).to_be_visible()
    expect(page.locator("[data-register-invoice]").filter(has_text=invoice)).to_have_count(1)
    capture(page, "08-owner-order-register.png")
    goto(page, "/FreshAuth/Pos/Orders?" + urlencode({"search": "CI-NO-SUCH-ORDER-ACCEPTANCE"}))
    expect(page.locator("[data-register-empty=true]")).to_be_visible()
    goto(pos, "/FreshAuth/Pos/Register")
    expect(pos.locator("[data-register-id]")).to_be_visible()
    capture(pos, "09-cash-register.png")

    mobile = context(browser, width=390, height=844)
    rtl = mobile.new_page()
    goto(rtl, "/FreshAuth/Workspace")
    rtl.locator('form[action*="/FreshAuth/SetLanguage"] button[value="ar-KW"]').first.click()
    expect(rtl.locator("html")).to_have_attribute("dir", "rtl")
    goto(rtl, "/FreshAuth/Pos/Booking")
    expect(rtl.locator("html")).to_have_attribute("dir", "rtl")
    expect(rtl.locator("#product-grid button").first).to_be_visible()
    capture(rtl, "05-pos-mobile-arabic.png")

    goto(rtl, "/FreshAuth/Pos/Orders?" + urlencode({"search": invoice}))
    expect(rtl.locator("html")).to_have_attribute("dir", "rtl")
    expect(rtl.locator("[data-register-invoice]").filter(has_text=invoice)).to_have_count(1)
    capture(rtl, "10-arabic-order-register.png")

    tailor = context(browser, ".tailor")
    job = tailor.new_page()
    goto(job, "/FreshAuth/Workspace")
    expect(job.locator("[data-dashboard-tailor=true]")).to_be_visible()
    expect(job.locator("[data-new-job-alert=true]")).to_be_visible()
    expect(job.locator("[data-delivery-alerts=true]")).to_have_count(0)
    expect(job.locator('[data-kpi="collection"]')).to_have_count(0)
    capture(job, "06-tailor-dashboard.png")
    goto(job, "/FreshAuth/JobCards/Index")
    expect(job.get_by_role("heading", name="Tailor jobs")).to_be_visible()
    capture(job, "11-tailor-jobs.png")
    denied = job.goto(BASE + "/FreshAuth/Pos/Orders", wait_until="domcontentloaded")
    assert denied is not None and denied.status == 403, "Tailor accessed financial order register"
    # Full write lifecycle, after all HTTP/SQL fixture reconciliation.
    # Never run these synthetic transactions against a persistent client database.
    goto(page, "/FreshAuth/Customers/Create")
    expect(page.locator("#NationalId")).to_be_hidden()
    expect(page.locator("#City")).to_be_hidden()
    expect(page.locator("#Area")).to_be_visible()
    for code,prefix in [("SA","+966"),("AE","+971"),("BH","+973"),("QA","+974"),("OM","+968"),("KW","+965")]:
        page.locator("#CountryCode").select_option(code)
        expect(page.locator("[data-dial-prefix]").first).to_have_text(prefix)
        if code=="KW":
            expect(page.locator("#Area")).to_be_visible()
            expect(page.locator("#City")).to_be_hidden()
            assert not page.locator("#House").evaluate("(el)=>el.required")
        else:
            expect(page.locator("#Area")).to_be_hidden()
            expect(page.locator("#City")).to_be_visible()
            assert page.locator("#City").evaluate("(el)=>el.required")== (code!="OM")
        if code=="OM":
            expect(page.locator("#NationalId")).to_be_visible()
            assert page.locator("#NationalId").evaluate("(el)=>el.required")
        else:
            expect(page.locator("#NationalId")).to_be_hidden()
        if code=="SA":
            expect(page.locator("#ShortAddress")).to_be_visible()
            page.locator("#House").fill("123")
            assert not page.locator("#House").evaluate("(el)=>el.checkValidity()")
            page.locator("#House").fill("1234")
            page.locator("#House").fill("")
            capture(page,"26-customer-saudi.png")
        else:
            expect(page.locator("#ShortAddress")).to_be_hidden()
    capture(page,"27-customer-kuwait.png")
    page.locator("#Name").fill("CI Browser Lifecycle")
    page.locator("#NameAr").fill("عميل اختبار المتصفح")
    page.locator("#Mobile").fill("98760199")
    page.get_by_role("button", name="Save", exact=True).click()
    expect(page.locator("tbody tr").filter(has_text="CI Browser Lifecycle")).to_have_count(1)
    capture(page, "12-new-customer.png")

    goto(pos, "/FreshAuth/Pos/Booking")
    expect(pos.locator("#catalogue-page")).to_contain_text("Page 1")
    pos.locator("#product-search").fill("CI-SERVICE")
    pos.locator("#find-product").click()
    expect(pos.locator("#product-grid button")).to_have_count(1)
    expect(pos.locator("#product-grid")).to_contain_text("CI-SERVICE")
    pos.locator("#product-grid button").click()
    measurement = pos.locator("#item-fields input[id^=measurement-]").first
    expect(measurement).to_be_visible()
    measurement.fill("101.25")
    pos.locator("[data-measurement-method]").first.select_option("2")
    expect(pos.locator("#add-line")).to_be_enabled()
    pos.locator("#add-line").click()
    expect(pos.locator("#cart-total")).to_have_text("5.125")
    pos.locator("#new-pos-customer").click()
    expect(pos.locator("#pos-customer-dialog")).to_be_visible()
    pos.locator("#Name").fill("CI POS New Customer")
    pos.locator("#Mobile").fill("98760198")
    pos.locator("#pos-customer-save").click()
    expect(pos.locator("#pos-customer-dialog")).to_be_hidden()
    expect(pos.locator("#customer-list option:checked")).to_contain_text("CI POS New Customer")
    expect(pos.locator("#cart-total")).to_have_text("5.125")
    print("CUSTOMER COUNTRY UI PASS: six countries, Saudi input validation, Oman-only protected ID, Kuwait optional address, POS creation and preserved cart.")
    pos.locator("#preview-delivery").click()
    expect(pos.locator("#delivery-quote")).to_be_visible()
    expect(pos.locator("#delivery-quote-summary")).to_contain_text("5.125 KWD")
    expect(pos.locator("#book-submit")).to_be_disabled()
    pos.locator("#confirm-delivery").check()
    expect(pos.locator("#book-submit")).to_be_enabled()
    with pos.expect_response(lambda response: "/FreshAuth/Pos/Book" == response.url.split(BASE)[-1]
                             and response.request.method == "POST") as booked_response:
        pos.locator("#book-submit").click()
    booking = booked_response.value
    assert booking.status == 200, "Browser booking failed: " + booking.text()[:300]
    order = booking.json()
    new_invoice = order["invoiceNumber"]
    assert new_invoice.startswith("IBD-S-") and str(order["grandTotal"]) == "5.125"
    expect(pos.locator("#booking-payment")).to_be_visible()
    capture(pos, "13-booked-order.png")
    pos.locator("#booking-payment").click()
    expect(pos.locator("#amount")).to_have_value("5.125")
    expect(pos.locator("[data-handover=true]")).to_have_count(0)

    # These are synthetic references to simulated externally confirmed payments,
    # not real KNET/card charges or a gateway integration test.
    def collect(amount, reference):
        pos.locator("#method").select_option("2")
        pos.locator("#amount").fill(amount)
        pos.locator("#reference").fill(reference)
        with pos.expect_response(lambda response: response.url.endswith("/FreshAuth/Pos/Collect")
                                 and response.request.method == "POST") as paid_response:
            pos.locator("#collect-submit").click()
        assert paid_response.value.status == 200, "Browser payment failed"
        pos.wait_for_load_state("domcontentloaded")

    collect("2.000", "CI-BROWSER-ADV-" + new_invoice)
    expect(pos.locator("#amount")).to_have_value("3.125", timeout=10000)
    capture(pos, "14-advance-payment.png")

    goto(job, "/FreshAuth/JobCards/Index")
    assigned = job.locator("[data-job-invoice]").filter(has_text=new_invoice)
    expect(assigned).to_have_count(1)
    expect(assigned.locator("[data-new-assignment=true]")).to_be_visible()
    capture(job, "19-assigned-job-notification.png")
    assigned.get_by_role("link").click()
    expect(job.locator("[data-job-card]")).to_contain_text("101.25")
    expect(job.locator("[data-job-card]")).to_contain_text("Flat garment measurement")
    goto(page,"/FreshAuth/Customers/Index?"+urlencode({"search":"96598760198"}))
    page.locator("tbody tr").filter(has_text="CI POS New Customer").get_by_role("link",name="History").click()
    page.get_by_role("link",name=new_invoice,exact=True).click()
    page.get_by_role("link",name="Measurements",exact=True).first.click()
    expect(page.locator("tbody")).to_contain_text("101.25")
    expect(page.locator("tbody")).to_contain_text("Flat garment measurement")
    capture(page,"36-measurement-history.png")
    print("MEASUREMENT METHOD BROWSER PASS: selected method, booked order snapshot, tailor job card and customer history.")
    card_path = job.url.removeprefix(BASE)
    expect(job.locator("[data-delivery-change=true]")).to_have_count(0)
    goto(page, card_path)
    change = page.locator("[data-delivery-change=true]")
    expect(change).to_be_visible()
    old_due = change.locator('input[name=oldDue]').input_value()
    # The CI shop calendar has all seven working days. First postpone by
    # one week, then restore the initial feasible reservation-backed date.
    new_due = (date.fromisoformat(old_due) + timedelta(days=7)).isoformat()
    def revise(target):
        form = page.locator("[data-delivery-change=true]")
        form.locator('input[name=due]').fill(target)
        form.locator('input[name=reason]').fill("CI confirmed revised delivery")
        form.locator('input[name=confirmed]').check()
        with page.expect_navigation(wait_until="domcontentloaded") as nav:
            form.locator("button").click()
        assert nav.value is not None and nav.value.status == 200, "Revision failed"
    revise(new_due)
    expect(page.locator('[data-delivery-change=true] input[name=oldDue]')).to_have_value(new_due)
    revise(old_due)
    expect(page.locator('[data-urgent-order=true]')).to_be_visible()
    goto(job, card_path)
    expect(job.locator("[data-urgent-order=true]")).to_be_visible()
    capture(job, "20-urgent-order.png")
    print("URGENT DELIVERY PASS: permission-scoped date revision, earlier approved date and tailor highlight.")
    expect(job.locator("[data-production-status]")).to_have_attribute("data-production-status","1")
    for next_stage in (2, 3, 4):
        with job.expect_navigation(wait_until="domcontentloaded"):
            job.locator("[data-production-update=true] button").click()
        expect(job.locator("[data-production-status]")).to_have_attribute("data-production-status",str(next_stage))
    expect(job.locator("[data-qc=true]")).to_have_count(0)
    capture(job, "15-tailor-qc-handoff.png")
    goto(job, "/FreshAuth/JobCards/Index")
    acknowledged=job.locator("[data-job-invoice]").filter(has_text=new_invoice)
    expect(acknowledged).to_have_count(1)
    expect(acknowledged.locator("[data-new-assignment=true]")).to_have_count(0)

    goto(pos, card_path)
    pos.locator("#qc-reason").fill("CI fitting adjustment")
    with pos.expect_navigation(wait_until="domcontentloaded"):
        pos.locator('[data-qc=true] button[value=false]').click()
    expect(pos.locator("[data-production-status]")).to_have_attribute("data-production-status","3")
    goto(job, card_path)
    with job.expect_navigation(wait_until="domcontentloaded"):
        job.locator("[data-production-update=true] button").click()
    expect(job.locator("[data-production-status]")).to_have_attribute("data-production-status","4")
    goto(pos, card_path)
    pos.locator("#qc-reason").fill("CI final quality approved")
    with pos.expect_navigation(wait_until="domcontentloaded"):
        pos.locator('[data-qc=true] button[value=true]').click()
    expect(pos.locator("[data-production-status]")).to_have_attribute("data-production-status","5")
    capture(pos, "16-quality-approved.png")

    goto(pos, "/FreshAuth/Pos/Payment?" + urlencode({"invoice": new_invoice}))
    expect(pos.locator("[data-order-ready]")).to_have_attribute("data-order-ready","true")
    expect(pos.locator("[data-handover=true]")).to_have_count(0)
    collect("3.125", "CI-BROWSER-BAL-" + new_invoice)
    expect(pos.locator("[data-handover=true]")).to_be_visible(timeout=10000)
    pos.locator('[data-handover=true] input[name=confirmed]').check()
    with pos.expect_navigation(wait_until="domcontentloaded"):
        pos.locator("[data-handover=true] button").click()
    expect(pos.locator("[data-order-status]")).to_have_attribute("data-order-status","6")
    expect(pos.locator("[data-handover=true]")).to_have_count(0)
    capture(pos, "17-order-delivered.png")
    pos.locator('a[href*="/Pos/Receipt?id="]').click()
    expect(pos.locator("[data-receipt-total]")).to_have_text("5.125")
    expect(pos.locator("[data-receipt-balance]")).to_have_text("0.000")
    capture(pos, "18-final-receipt.png")
    assert not errors, "Browser lifecycle JavaScript errors: " + str(errors)
    print("BROWSER WRITE LIFECYCLE PASS: new customer, actual booking, advance, tailor stages, alteration, QC, balance, handover and receipt.")
    goto(page, "/FreshAuth/Inventory/Usage?code=CI-UI-MAT")
    expect(page.locator("[data-material-report=true]")).to_be_visible()
    expect(page.locator('[data-usage-code="CI-UI-MAT"]')).to_have_attribute("data-net","2.000")
    expect(page.locator('[data-usage-code="CI-UI-MAT"]')).to_have_attribute("data-balance","15.249")
    capture(page,"24-material-usage-desktop.png")
    report_mobile=context(browser,".owner",width=390,height=844)
    report_page=report_mobile.new_page()
    goto(report_page,"/FreshAuth/Workspace")
    report_page.locator('form[action*="/FreshAuth/SetLanguage"] button[value="ar-KW"]').first.click()
    goto(report_page,"/FreshAuth/Inventory/Usage?code=CI-UI-MAT")
    expect(report_page.locator("html")).to_have_attribute("dir","rtl")
    expect(report_page.locator("[data-material-report=true]")).to_be_visible()
    assert report_page.evaluate("document.documentElement.scrollWidth <= window.innerWidth + 2"), "Material report horizontal overflow"
    capture(report_page,"25-material-usage-arabic-mobile.png")
    goto(report_page,"/FreshAuth/Customers/Create")
    expect(report_page.locator("html")).to_have_attribute("dir","rtl")
    report_page.locator("#CountryCode").select_option("OM")
    expect(report_page.locator("#NationalId")).to_be_visible()
    expect(report_page.locator("#Area")).to_be_hidden()
    assert report_page.evaluate("document.documentElement.scrollWidth <= window.innerWidth + 2"), "Customer form horizontal overflow"
    capture(report_page,"28-customer-arabic-mobile.png")
    report_mobile.close()
    # Client proposal: desktop, tablet and Arabic mobile, using the owner role.
    goto(page, "/FreshAuth/Products/AlterationReview")
    expect(page.locator("[data-service-proposal]")).to_have_count(14)
    expect(page.locator("[data-inspection-price=true]")).to_have_count(4)
    capture(page, "21-alterations-desktop.png")
    page.locator('a[href*="CreateCategory?alteration"]').click()
    expect(page.locator("#CategoryType")).to_have_value("2")
    expect(page.locator("#Name")).to_have_value("Alteration & Repair Services")
    page.get_by_role("button",name="Save draft").click()
    goto(page, "/FreshAuth/Products/AlterationReview")
    expect(page.locator("[data-create-service=true]")).to_have_count(10)
    page.locator('[data-service-proposal="IBD-ALT-01"] a').click()
    expect(page.locator("#ProductCode")).to_have_value("IBD-ALT-01")
    expect(page.locator("#ProductType")).to_have_value("3")
    expect(page.locator("#RegularPrice")).to_have_value("2.000")
    page.locator("#EstimatedMinutes").fill("20") # Synthetic test duration only.
    page.get_by_role("button",name="Save & configure").click()
    goto(page, "/FreshAuth/Products/AlterationReview")
    expect(page.locator('[data-service-proposal="IBD-ALT-01"]')).to_contain_text("Inactive draft")
    expect(page.locator("[data-create-service=true]")).to_have_count(9)
    goto(pos, "/FreshAuth/Pos/Booking")
    pos.locator("#product-search").fill("IBD-ALT-01")
    pos.locator("#find-product").click()
    expect(pos.locator("#catalogue-page")).to_contain_text("0 of up to")
    expect(pos.locator("#product-grid button")).to_have_count(0)
    denied=job.goto(BASE+"/FreshAuth/Products/AlterationReview")
    assert denied is not None and denied.status==403
    for width,height,arabic,filename in [(820,1180,False,"22-alterations-tablet.png"),(390,844,True,"23-alterations-arabic-mobile.png")]:
        review_context=context(browser,".owner",width=width,height=height)
        review=review_context.new_page()
        goto(review,"/FreshAuth/Workspace")
        if arabic:
            review.locator('form[action*="/FreshAuth/SetLanguage"] button[value="ar-KW"]').first.click()
            expect(review.locator("html")).to_have_attribute("dir","rtl")
        goto(review,"/FreshAuth/Products/AlterationReview")
        expect(review.locator("[data-service-proposal]")).to_have_count(14)
        assert review.evaluate("document.documentElement.scrollWidth <= window.innerWidth + 2"), "Proposal horizontal overflow"
        capture(review,filename)
        review_context.close()
    print("ALTERATION REVIEW PASS: 14 proposals, 4 inspection prices, saved inactive service, POS exclusion, permissions, tablet and RTL mobile.")
    # Administrative availability change only; the delivered order remains historical.
    goto(page,"/FreshAuth/Products/Index?search=CI-SERVICE")
    page.get_by_role("link",name="CI-SERVICE",exact=True).click()
    deactivate=page.locator("[data-product-deactivate=true]")
    expect(deactivate).to_be_visible()
    deactivate.locator('input[name=confirmed]').check()
    with page.expect_response(lambda r: "/Products/Deactivate" in r.url and r.request.method=="POST") as deactivated:
        deactivate.locator("button").click()
    assert deactivated.value.status==302,"Product deactivation failed"
    expect(page.locator("[data-product-deactivate=true]")).to_have_count(0)
    page.locator('a[href*="/Products/ActivationReview?"]').click()
    expect(page.locator('[data-check="release"]')).to_have_attribute("data-result","blocked")
    page.locator('input[name=confirmed]').check()
    page.get_by_role("button",name="Activate product",exact=True).click()
    expect(page.locator("[data-product-deactivate=true]")).to_be_visible()
    print("PRODUCT AVAILABILITY BROWSER PASS: confirmed deactivation and existing activation review, no product deletion.")
    browser.close()
print("BROWSER ACCEPTANCE PASS: original gallery, POS cart, receipt, customer/order registers, cash register, Arabic mobile and tailor isolation.")
