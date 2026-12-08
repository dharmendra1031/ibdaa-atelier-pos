"""Real Chromium catalogue acceptance against the disposable V2 application."""
import base64
import os
import re
from playwright.sync_api import sync_playwright, expect

BASE = "https://127.0.0.1:5443"
PNG = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aKXcAAAAASUVORK5CYII=")

with sync_playwright() as pw:
    browser = pw.chromium.launch()
    ctx = browser.new_context(ignore_https_errors=True, viewport={"width": 1440, "height": 1000})
    page = ctx.new_page()
    errors = []
    page.on("pageerror", lambda e: errors.append(str(e)))
    def goto(path):
        r = page.goto(BASE + path, wait_until="domcontentloaded")
        assert r is not None and r.status == 200, path
    def section(name):
        return page.get_by_role("heading", name=name, exact=True).locator("..")
    def save(path):
        page.locator("[data-editor-save]").click()
        expect(page).to_have_url(re.compile(re.escape(BASE + path) + r"(?:\?.*)?$"))
    goto("/login")
    token = page.locator("#loginForm input[name=__RequestVerificationToken]").input_value()
    result = ctx.request.post(BASE + "/login", form={
        "UserName": "catalogue-owner", "Password": os.environ["IBDAA_CATALOGUE_CI_LOGIN"],
        "__RequestVerificationToken": token}, max_redirects=0)
    assert result.status == 302, "Real owner authentication failed"
    goto("/categories/create")
    expect(page.locator("[data-editor-save]")).to_be_enabled()
    basic = section("Basic details")
    basic.get_by_label("English name", exact=True).fill("Browser Category")
    basic.get_by_label("Arabic name", exact=True).fill("فئة المتصفح")
    sec = section("Default measurements")
    sec.get_by_role("button", name="New measurement", exact=True).click()
    sec.get_by_label("Code", exact=True).fill("BROWSER-LENGTH")
    sec.get_by_label("English label", exact=True).fill("Length")
    sec.get_by_label("Arabic label", exact=True).fill("الطول")
    sec.get_by_label("Measurement method", exact=True).select_option("2")
    sec.get_by_label("Minimum", exact=True).fill("10")
    sec.get_by_label("Maximum", exact=True).fill("200")
    save("/categories")
    row = page.get_by_role("row").filter(has_text="Browser Category")
    row.get_by_role("link", name="Edit", exact=True).click()
    expect(section("Default measurements").get_by_label("English label", exact=True)).to_have_value("Length")
    section("Basic details").get_by_label("English name", exact=True).fill("Browser Category Edited")
    save("/categories")
    goto("/products/create")
    basic = section("Basic details")
    basic.get_by_label("Category", exact=True).select_option(label="Browser Category Edited")
    expect(section("Product measurements").get_by_label("English label", exact=True)).to_have_value("Length")
    basic.get_by_label("Product code", exact=True).fill("CI-BROWSER")
    basic.get_by_label("English name", exact=True).fill("Browser Product")
    basic.get_by_label("Arabic name", exact=True).fill("منتج المتصفح")
    basic.get_by_label("Price (KWD)", exact=True).fill("12.500")
    basic.get_by_label("Production minutes", exact=True).fill("45")
    basic.get_by_label("Size required", exact=True).check()
    basic.get_by_label("Colour required", exact=True).check()
    basic.get_by_label("Active", exact=True).check()
    sizes = section("Sizes")
    sizes.locator("select").first.select_option(label="M")
    sizes.get_by_role("button", name="Add selected", exact=True).click()
    colours = section("Colours")
    colours.locator("select").first.select_option(label="Blue")
    colours.get_by_role("button", name="Add selected", exact=True).click()
    section("Size chart").get_by_label("M Length", exact=True).fill("99")
    page.locator("#newCataloguePhotos").set_input_files({"name": "fixture.png", "mimeType": "image/png", "buffer": PNG})
    save("/products")
    row = page.get_by_role("row").filter(has_text="CI-BROWSER")
    expect(row).to_contain_text("12.500")
    row.get_by_role("link", name="Edit", exact=True).click()
    expect(section("Size chart").get_by_label("M Length", exact=True)).to_have_value("99")
    photo = section("Existing photos").locator("img")
    expect(photo).to_have_count(1)
    photo.scroll_into_view_if_needed()
    page.wait_for_function("img => img.complete && img.naturalWidth > 0", arg=photo.element_handle())
    section("Basic details").get_by_label("Price (KWD)", exact=True).fill("13.000")
    section("Size chart").get_by_label("M Length", exact=True).fill("100")
    save("/products")
    row = page.get_by_role("row").filter(has_text="CI-BROWSER")
    expect(row).to_contain_text("13.000")
    row.get_by_role("link", name="Edit", exact=True).click()
    expect(section("Size chart").get_by_label("M Length", exact=True)).to_have_value("100")
    assert not errors, errors
    print("PASS: browser category create/edit, product create/edit, reusable options, category defaults, size chart, PNG upload and decoded preview")
    ctx.close()
    browser.close()
