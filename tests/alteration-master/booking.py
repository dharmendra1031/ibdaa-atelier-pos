"""Independent alteration draft acceptance; no production or financial writes."""
import os,json,re,uuid
from playwright.sync_api import sync_playwright,expect

BASE="https://127.0.0.1:5443"
with sync_playwright() as pw:
    browser=pw.chromium.launch()
    ctx=browser.new_context(ignore_https_errors=True,viewport={"width":390,"height":844})
    page=ctx.new_page()
    page.set_default_timeout(10000)
    page.set_default_navigation_timeout(15000)
    ctx.set_default_timeout(15000)
    print('ALT02: login and activate fixture service',flush=True)
    page.goto(BASE+"/login")
    page.locator("#UserName").fill("catalogue-owner")
    page.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    page.locator("#loginForm button[type=submit]").click()
    expect(page).to_have_url(BASE+"/dashboard",timeout=15000)
    page.goto(BASE+"/alteration-master")
    page.locator("[data-alteration-id]").filter(has_text="Dishdasha Sleeve Shortening").get_by_role("link",name="Edit").click()
    page.locator("#WorkMinutes").fill("15")
    page.locator("#IsActive").check()
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    assert page.goto(BASE+"/alteration-booking").status==200
    # The master test activated the independent repair, and we activated a fixed service above.
    expect(page.locator("#alt-service option")).to_have_count(3)
    page.locator("#alt-customer").fill("CI alteration customer")
    page.locator("#alt-mobile").fill("+96555501234")
    page.locator("#alt-service").select_option(page.locator("#alt-service option").filter(has_text="Dishdasha Sleeve Shortening").get_attribute("value"))
    page.locator("[data-add-service]").click()
    fixed=page.locator("[data-booking-line]").first
    expect(fixed.locator("[data-booking-measurement]")).to_have_count(1)
    fixed.get_by_label("Current Sleeve Length (cm)").fill("60")
    fixed.get_by_label("Required Sleeve Length (cm)").fill("57")
    fixed.get_by_label("Garment description (optional)").fill("Black garment")
    fixed.get_by_label("Alteration instructions").fill("Shorten both sleeves")
    page.locator("#alt-service").select_option(page.locator("#alt-service option").filter(has_text="CI independent repair").get_attribute("value"))
    page.locator("[data-add-service]").click()
    variable=page.locator("[data-booking-line]").last
    expect(variable.locator("[data-booking-measurement]")).to_have_count(0)
    variable.get_by_label("Inspected final price (KWD)").fill("3.000")
    variable.get_by_label("Alteration instructions").fill("Repair seam")
    expect(page.locator("[data-draft-total]")).to_have_text("5.000 KWD")
    form=page.locator("[data-alteration-booking]")
    token=form.locator('input[name="__RequestVerificationToken"]').input_value()
    key=form.locator('input[name="requestKey"]').input_value()
    catalogue=json.loads(form.locator("[data-booking-options]").text_content())
    s=next(s for s in catalogue if s["name"]=="Dishdasha Sleeve Shortening")
    print("ALT02: verify rejected price and required measurements",flush=True)
    bad=[dict(serviceId=s["id"],version=s["version"],quantity=1,price=1.000,garment="",instructions="",measurements=[dict(index=0,current=60,target=57)])]
    response=ctx.request.post(BASE+"/alteration-booking",form=dict(__RequestVerificationToken=token,requestKey=key,customer="CI alteration customer",mobile="+96555501234",payload=json.dumps(bad)),max_redirects=0,timeout=15000)
    assert response.status==400 and 'price' in response.text().lower(), (response.status,response.text())
    bad[0]["price"]=2.000
    bad[0]["measurements"]=[]
    response=ctx.request.post(BASE+"/alteration-booking",form=dict(__RequestVerificationToken=token,requestKey=key,customer="CI alteration customer",mobile="+96555501234",payload=json.dumps(bad)),max_redirects=0,timeout=15000)
    assert response.status==400 and "measurement" in response.text().lower(), (response.status,response.text())
    # Verify persistence and idempotency without depending on frontend navigation.
    # Use a separate request key; the real browser still submits its own draft below.
    print("ALT02: valid native HTTP draft save",flush=True)
    variable_service=next(x for x in catalogue if x["name"]=="CI independent repair")
    valid=[dict(serviceId=s["id"],version=s["version"],quantity=1,price=2,garment="Black garment",instructions="Shorten both sleeves",measurements=[dict(index=0,current=60,target=57)]),
        dict(serviceId=variable_service["id"],version=variable_service["version"],quantity=1,price=3,garment="",instructions="Repair seam",measurements=[])]
    direct=dict(__RequestVerificationToken=token,requestKey=str(uuid.uuid4()),customer="CI native alteration customer",mobile="+96555501234",payload=json.dumps(valid))
    saved_direct=ctx.request.post(BASE+"/alteration-booking",form=direct,max_redirects=0,timeout=15000)
    assert saved_direct.status==302,(saved_direct.status,saved_direct.text()[:1500])
    location=saved_direct.headers["location"]
    assert re.fullmatch(r"/alteration-booking/draft\?id=\d+",location),location
    print("ALT02: native HTTP replay",flush=True)
    replay=ctx.request.post(BASE+"/alteration-booking",form=direct,max_redirects=0,timeout=15000)
    assert replay.status==302 and replay.headers.get("location")==location,(replay.status,replay.text()[:1500])
    detail=ctx.request.get(BASE+location,timeout=15000)
    assert detail.status==200 and "5.000 KWD" in detail.text(),(detail.status,detail.text()[:1500])
    unconfigured=ctx.request.get(BASE+location+"&region=KW",timeout=15000)
    assert unconfigured.status==200 and "data-policy-unconfigured" in unconfigured.text() and "data-policy-date" not in unconfigured.text()
    assert ctx.request.get(BASE+location+"&region=US",timeout=15000).status==400
    print("PASS: native draft persistence, replay and unconfigured delivery policy",flush=True)
    # Standalone repair without any measurement is valid and remains measurement-free.
    repair_only=dict(direct,requestKey=str(uuid.uuid4()),payload=json.dumps([valid[1]]))
    repaired=ctx.request.post(BASE+"/alteration-booking",form=repair_only,max_redirects=0,timeout=15000)
    assert repaired.status==302,(repaired.status,repaired.text()[:1500])
    repair_detail=ctx.request.get(BASE+repaired.headers["location"],timeout=15000)
    assert repair_detail.status==200,(repair_detail.status,repair_detail.text()[:1500])
    assert "3.000 KWD" in repair_detail.text() and "data-saved-measurement" not in repair_detail.text(),repair_detail.text()[:1500]
    print("PASS: repair-only draft saves with no measurements",flush=True)
    # Verify the JSON contract separately because immediate navigation can discard response bodies.
    ajax_form=dict(direct,requestKey=str(uuid.uuid4()))
    ajax=ctx.request.post(BASE+"/alteration-booking",form=ajax_form,headers={"X-Atelier-Form":"1"},max_redirects=0,timeout=15000)
    assert ajax.status==200,(ajax.status,ajax.text()[:1500])
    contract=ajax.json()
    assert contract.get("saved") is True and isinstance(contract.get("destination"),str),contract
    assert re.fullmatch(r"/alteration-booking/draft\?id=\d+",contract["destination"]),contract
    ajax_detail=ctx.request.get(BASE+contract["destination"],timeout=15000)
    assert ajax_detail.status==200 and "5.000 KWD" in ajax_detail.text()
    print("PASS: AJAX save response and persisted draft",flush=True)
    print("ALT02: real browser form submit",flush=True)
    with page.expect_response(lambda resp: resp.url==BASE+"/alteration-booking" and resp.request.method=="POST",timeout=15000) as saved_response:
        page.locator("[data-save-draft]").click(timeout=10000)
    result=saved_response.value
    # Test real browser submission and the saved page without rereading the discarded body.
    assert result.status==200, f"Valid browser draft save HTTP {result.status}"
    assert "application/json" in result.headers.get("content-type",""),result.headers.get("content-type")
    assert result.request.headers.get("x-atelier-form")=="1"
    expect(page).to_have_url(re.compile(BASE+r"/alteration-booking/draft\?id=\d+"),timeout=15000)
    saved=page.url
    assert saved not in (BASE+location,BASE+contract["destination"]),"Browser unexpectedly reused a separate request"
    expect(page.locator("[data-saved-alteration-draft]")).to_be_visible()
    expect(page.locator("[data-saved-alteration-line]").last.locator("[data-saved-measurement]")).to_have_count(0)
    print("ALT02: saved browser draft and historical snapshot checks",flush=True)
    expect(page.locator("[data-saved-total]")).to_have_text("5.000 KWD")
    expect(page.locator("[data-saved-alteration-line]")).to_have_count(2)
    expect(page.locator("[data-saved-measurement]")).to_contain_text("57")
    expect(page.locator("[data-saved-alteration-line]").first).to_contain_text("Shorten both sleeves")
    page.goto(BASE+"/alteration-master")
    page.locator("[data-alteration-id]").filter(has_text="Dishdasha Sleeve Shortening").get_by_role("link",name="Edit").click()
    page.locator("#Price").fill("2.750")
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    assert page.goto(saved).status==200
    expect(page.locator("[data-saved-total]")).to_have_text("5.000 KWD")
    expect(page.locator("[data-saved-measurement]")).to_contain_text("57")
    ctx.close()
    browser.close()
print("PASS: independent two-service alteration draft, dynamic measurements, invalid price/required measurement rejection, immutable price and measurement snapshots")
