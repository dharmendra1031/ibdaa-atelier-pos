"""Shared tailor calendar and independent alteration service skills acceptance."""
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
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.get_by_role("button",name="Configure").click()
    form=page.locator("[data-alteration-capacity-form]")
    expect(form).to_be_visible()
    token=form.locator('input[name="__RequestVerificationToken"]').input_value()
    skill=form.get_by_label("Dishdasha Sleeve Shortening",exact=False)
    service_id=skill.get_attribute("value")
    # Shared calendar is read from Tailor Master; alteration only changes service skills.
    expect(page.locator("[data-shared-daily]")).to_have_text("480")
    expect(form.locator('input[name=daily],input[name=off],textarea[name=leave]')).to_have_count(0)
    assert ctx.request.post(BASE+"/alteration-capacity",form=dict(__RequestVerificationToken=token,id=id,daily=90,skills=service_id),max_redirects=0).status==400
    skill.check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator("[data-save-alteration-capacity]").click()
    expect(page).to_have_url(BASE+"/alteration-capacity?id="+id)
    expect(page.locator("[data-shared-daily]")).to_have_text("480")
    expect(skill).to_be_checked()
    stale=ctx.request.post(BASE+"/alteration-capacity",form=dict(__RequestVerificationToken=token,id=id,skills=service_id),max_redirects=0)
    assert stale.status==409,stale.status
    page.get_by_role("link",name="Manage shared calendar").click()
    expect(page.locator('input[name="hours"]')).to_have_value("8")
    expect(page.locator('input[name="extraMinutes"]')).to_have_value("0")
    # Preserve the ordinary tailoring configuration while editing only alteration policy.
    assert page.goto(BASE+"/settings").status==200
    original_mode=page.locator("#automatic-tailor-assignment").is_checked()
    assert page.goto(BASE+"/settings/alteration").status==200
    policy=page.locator("[data-alteration-policy]")
    expect(page.locator("#alt-assignment")).to_have_value("")
    expect(page.locator("#alt-kuwait-days")).to_have_value("")
    expect(page.locator("#alt-gcc-days")).to_have_value("")
    policy_token=policy.locator('input[name="__RequestVerificationToken"]').input_value()
    expected=policy.locator('input[name="expected"]').input_value()
    invalid=dict(__RequestVerificationToken=policy_token,expected=expected,automatic="false",kuwaitDays=0,gccDays=5)
    assert ctx.request.post(BASE+"/settings/alteration",form=invalid,max_redirects=0).status==400
    page.locator("#alt-assignment").select_option("false")
    page.locator("#alt-kuwait-days").fill("3")
    page.locator("#alt-gcc-days").fill("5")
    with page.expect_navigation(wait_until="domcontentloaded"):
        policy.get_by_role("button",name="Save settings").click()
    expect(page.locator("#alt-assignment")).to_have_value("false")
    expect(page.locator("#alt-kuwait-days")).to_have_value("3")
    expect(page.locator("#alt-gcc-days")).to_have_value("5")
    stale_policy=dict(invalid,kuwaitDays=4)
    assert ctx.request.post(BASE+"/settings/alteration",form=stale_policy,max_redirects=0).status==409
    assert page.goto(BASE+"/settings").status==200
    assert page.locator("#automatic-tailor-assignment").is_checked()==original_mode
    print("PASS: independent admin alteration policy, no default dates, invalid/stale writes, tailoring assignment unchanged",flush=True)
    cashier=browser.new_context(ignore_https_errors=True)
    cp=cashier.new_page()
    cp.goto(BASE+"/login")
    cp.locator("#UserName").fill("ci-cashier")
    cp.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    cp.locator("#loginForm button[type=submit]").click()
    expect(cp).to_have_url(BASE+"/dashboard")
    assert cp.goto(BASE+"/alteration-capacity").status==403
    assert cp.goto(BASE+"/settings/alteration").status==403
    cashier.close()
    ctx.close()
    browser.close()
print("PASS: shared tailor calendar, independent alteration service skills, stale write and cashier denial")
