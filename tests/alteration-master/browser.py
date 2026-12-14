"""Independent Alteration Master acceptance. Disposable catalogue CI app only."""
import os
import re
from playwright.sync_api import sync_playwright, expect

BASE="https://127.0.0.1:5443"
with sync_playwright() as pw:
    browser=pw.chromium.launch()
    ctx=browser.new_context(ignore_https_errors=True,viewport={"width":390,"height":844})
    page=ctx.new_page()
    page.goto(BASE+"/login")
    page.locator("#UserName").fill("catalogue-owner")
    page.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    page.locator("#loginForm button[type=submit]").click()
    expect(page).to_have_url(BASE+"/dashboard",timeout=15000)
    assert page.goto(BASE+"/alteration-master").status==200
    expect(page.locator("[data-alteration-id]")).to_have_count(14)
    expect(page.locator("[data-alteration-id]").filter(has_text="Inactive")).to_have_count(14)
    page.get_by_role("link",name="Add service").click()
    expect(page.locator("[data-alteration-measurement]")).to_have_count(0)
    page.locator("#Name").fill("CI independent repair")
    page.locator("#NameAr").fill("إصلاح مستقل تجريبي")
    page.locator("#PriceType").select_option("2")
    page.locator("#Price").fill("2.500")
    page.locator("#WorkMinutes").fill("15")
    page.locator("#IsActive").check()
    page.get_by_role("button",name="Add measurement").click()
    row=page.locator("[data-alteration-measurement]").first
    row.locator('[data-field="Name"]').fill("Length")
    row.locator('[data-field="NameAr"]').fill("الطول")
    page.get_by_role("button",name="Add measurement").click()
    row=page.locator("[data-alteration-measurement]").last
    row.locator('[data-field="Name"]').fill("Width")
    row.locator('[data-field="NameAr"]').fill("العرض")
    row.locator('[data-field="Unit"]').select_option("inch")
    row.locator('[data-field="IsRequired"]').select_option("false")
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    service=page.locator("[data-alteration-id]").filter(has_text="CI independent repair")
    expect(service).to_contain_text("From 2.500")
    service.get_by_role("link",name="Edit").click()
    expect(page.locator("[data-alteration-measurement]")).to_have_count(2)
    expect(page.locator('[data-field="Unit"]').last).to_have_value("inch")
    expect(page.locator('[data-field="IsRequired"]').last).to_have_value("false")
    page.locator("[data-alteration-measurement]").first.get_by_role("button",name="Remove").click()
    page.locator("[data-alteration-measurement]").last.get_by_role("button",name="Remove").click()
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    service.get_by_role("link",name="Edit").click()
    expect(page.locator("[data-alteration-measurement]")).to_have_count(0)
    ctx.close()
    browser.close()
print("PASS: standalone Alteration Master, 14 drafts, independent multi-measurement create/edit/remove, variable price and mobile form")
