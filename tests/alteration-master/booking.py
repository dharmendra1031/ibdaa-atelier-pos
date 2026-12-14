"""Independent alteration draft acceptance; no production or financial writes."""
import os,json,re
from playwright.sync_api import sync_playwright,expect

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
    bad=[dict(serviceId=s["id"],version=s["version"],quantity=1,price=1.000,garment="",instructions="",measurements=[dict(index=0,current=60,target=57)])]
    response=ctx.request.post(BASE+"/alteration-booking",form=dict(__RequestVerificationToken=token,requestKey=key,customer="CI alteration customer",mobile="+96555501234",payload=json.dumps(bad)),max_redirects=0)
    assert response.status==400 and 'price' in response.text().lower(), (response.status,response.text())
    bad[0]["price"]=2.000
    bad[0]["measurements"]=[]
    response=ctx.request.post(BASE+"/alteration-booking",form=dict(__RequestVerificationToken=token,requestKey=key,customer="CI alteration customer",mobile="+96555501234",payload=json.dumps(bad)),max_redirects=0)
    assert response.status==400 and "measurement" in response.text().lower(), (response.status,response.text())
    with page.expect_request(lambda req: req.url==BASE+"/alteration-booking" and req.method=="POST") as posted, page.expect_response(lambda resp: resp.url==BASE+"/alteration-booking" and resp.request.method=="POST") as saved_response:
        page.locator("[data-save-draft]").click()
    result=saved_response.value
    assert result.status==200, f"Valid draft save HTTP {result.status}: {result.text()[:1500]}"
    contract=result.json()
    assert contract.get("saved") is True and isinstance(contract.get("destination"),str),contract
    expect(page).to_have_url(re.compile(BASE+r"/alteration-booking/draft\?id=\d+"))
    saved=page.url
    raw=posted.value.post_data_buffer
    content_type=posted.value.headers["content-type"]
    replay=ctx.request.post(BASE+"/alteration-booking",data=raw,headers={"Content-Type":content_type},max_redirects=0)
    assert replay.status==302,replay.status
    assert replay.headers["location"]==saved.removeprefix(BASE),replay.headers["location"]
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
