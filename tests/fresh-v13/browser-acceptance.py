"""Real Chromium acceptance, using disposable test sessions; no extra business writes."""
import http.cookiejar
import os
from pathlib import Path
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
    capture(page, "01-owner-dashboard.png")

    goto(page, "/FreshAuth/Products/Index?search=IBD-WEB-001")
    page.get_by_role("link", name="IBD-WEB-001", exact=True).click()
    page.locator('a[href*="/Products/Gallery?"]').click()
    imgs = page.locator('img[src*="/Products/GalleryImage?"]')
    assert imgs.count() > 0, "Original gallery is empty"
    for img in imgs.all():
        img.scroll_into_view_if_needed()
        expect(img).to_be_visible()
        img.evaluate("(img) => img.decode()")
        assert img.evaluate("(img) => img.naturalWidth > 0"), "Original image failed to decode"
    capture(page, "02-original-gallery.png")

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
    expect(pos.locator("#customer-list option")).to_have_count(2)
    pos.locator("#customer-list").select_option(index=1)
    expect(pos.locator("#book-submit")).to_be_enabled()
    capture(pos, "03-pos-cart.png")
    pos.locator("#product-search").fill("CI-READY")
    pos.locator("#find-product").click()
    expect(pos.locator("#product-grid")).to_contain_text("CI-READY")
    expect(pos.locator("#cart-total")).to_have_text("5.125")
    assert not errors, "POS JavaScript error"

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
    expect(job.locator('[data-kpi="collection"]')).to_have_count(0)
    capture(job, "06-tailor-dashboard.png")
    goto(job, "/FreshAuth/JobCards/Index")
    expect(job.get_by_role("heading", name="Tailor jobs")).to_be_visible()
    capture(job, "11-tailor-jobs.png")
    denied = job.goto(BASE + "/FreshAuth/Pos/Orders", wait_until="domcontentloaded")
    assert denied is not None and denied.status == 403, "Tailor accessed financial order register"
    browser.close()
print("BROWSER ACCEPTANCE PASS: original gallery, POS cart, receipt, customer/order registers, cash register, Arabic mobile and tailor isolation.")
