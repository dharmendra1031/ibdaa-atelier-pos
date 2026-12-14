"""Independent alteration skill/calendar configuration acceptance."""
import os
from playwright.sync_api import sync_playwright, expect
BASE="https://127.0.0.1:5443"
with sync_playwright() as pw:
    browser=pw.chromium.launch()
    ctx=browser.new_context(ignore_https_errors=True,viewport={"width":390,"height":844})
    page=ctx.new_page()
    page.set_default_timeout(10000)
    page.goto(BASE+"/login")
    page.locator("#UserName").fill("catalogue-owner")
    page.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    page.locator("#loginForm button[type=submit]").click()
    expect(page).to_have_url(BASE+"/dashboard")
    assert page.goto(BASE+"/alteration-capacity").status==200
    option=page.locator("#alt-tailor option").filter(has_text="CI-USER")
    id=option.get_attribute("value")
    page.locator("#alt-tailor").select_option(id)
    page.get_by_role("button",name="Configure").click()
    form=page.locator("[data-alteration-capacity-form]")
    expect(form).to_be_visible()
    token=form.locator('input[name="__RequestVerificationToken"]').input_value()
    skill=form.get_by_label("Dishdasha Sleeve Shortening",exact=False)
    service_id=skill.get_attribute("value")
    assert ctx.request.post(BASE+"/alteration-capacity",form=dict(__RequestVerificationToken=token,id=id,daily=0,skills=service_id),max_redirects=0).status==400
    page.locator("#alt-daily").fill("90")
    form.locator('input[name="off"][value="4"]').check()
    page.locator("#alt-leave").fill("2027-01-01")
    skill.check()
    page.locator("[data-save-alteration-capacity]").click()
    expect(page).to_have_url(BASE+"/alteration-capacity?id="+id)
    expect(page.locator("#alt-daily")).to_have_value("90")
    expect(page.locator("#alt-leave")).to_have_value("2027-01-01")
    expect(form.locator('input[name="off"][value="4"]')).to_be_checked()
    expect(skill).to_be_checked()
    stale=ctx.request.post(BASE+"/alteration-capacity",form=dict(__RequestVerificationToken=token,id=id,daily=120,skills=service_id),max_redirects=0)
    assert stale.status==409,stale.status
    cashier=browser.new_context(ignore_https_errors=True)
    cp=cashier.new_page()
    cp.goto(BASE+"/login")
    cp.locator("#UserName").fill("ci-cashier")
    cp.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    cp.locator("#loginForm button[type=submit]").click()
    expect(cp).to_have_url(BASE+"/dashboard")
    assert cp.goto(BASE+"/alteration-capacity").status==403
    cashier.close()
    ctx.close()
    browser.close()
print("PASS: independent alteration service skills, daily minutes, weekly off, leave, stale write and cashier denial")
