"""Independent Alteration Master acceptance. Disposable catalogue CI app only."""
import os
import base64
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
    png=base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aKXcAAAAASUVORK5CYII=")
    page.locator('input[name="image"]').set_input_files({"name":"service.png","mimeType":"image/png","buffer":png})
    expect(page.locator("[data-single-image-preview]")).to_be_visible()
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    service=page.locator("[data-alteration-id]").filter(has_text="CI independent repair")
    expect(service).to_contain_text("From 2.500")
    thumb=service.locator("[data-service-thumbnail]")
    expect(thumb).to_be_visible()
    assert ctx.request.get(BASE+thumb.get_attribute("src")).status==200
    service_id=service.get_attribute("data-alteration-id")
    photo_url=BASE+"/pos/alteration-photo?id="+service_id
    assert ctx.request.get(photo_url).status==200
    assert next(x for x in ctx.request.get(BASE+"/pos/booking-alterations").json() if str(x["id"])==service_id)["hasImage"]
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
    expect(page.locator("[data-single-image-preview]")).to_be_visible()
    initial_photo=ctx.request.get(photo_url)
    old=initial_photo.body()
    old_tag=initial_photo.headers["etag"]
    cache_policy=initial_photo.headers["cache-control"]
    assert "private" in cache_policy and "no-cache" in cache_policy and "must-revalidate" in cache_policy
    unchanged=ctx.request.get(photo_url,headers={"If-None-Match":old_tag})
    assert unchanged.status==304 and unchanged.body()==b""
    anonymous=browser.new_context(ignore_https_errors=True)
    try:
        denied=anonymous.request.get(photo_url,headers={"If-None-Match":old_tag},max_redirects=0)
        assert denied.status in (302,303,307,308,401,403),denied.status
    finally:
        anonymous.close()
    page.locator('input[name="image"]').set_input_files({"name":"bad.png","mimeType":"image/png","buffer":b"not an image"})
    page.locator("[data-alteration-save]").click()
    expect(page.locator("[data-form-feedback]")).to_contain_text("image")
    assert ctx.request.get(photo_url).body()==old
    page.evaluate("""async () => {
        const canvas=document.createElement('canvas');canvas.width=2200;canvas.height=1400;
        const c=canvas.getContext('2d');const gradient=c.createLinearGradient(0,0,2200,1400);
        gradient.addColorStop(0,'red');gradient.addColorStop(1,'blue');c.fillStyle=gradient;c.fillRect(0,0,2200,1400);
        const blob=await new Promise(r=>canvas.toBlob(r,'image/jpeg',1));
        const input=document.querySelector('input[name=image]');const data=new DataTransfer();
        data.items.add(new File([blob],'replacement.jpg',{type:'image/jpeg'}));input.files=data.files;
        input.dispatchEvent(new Event('change',{bubbles:true}));
    }""")
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    replaced=ctx.request.get(photo_url,headers={"If-None-Match":old_tag})
    assert replaced.status==200 and replaced.headers["content-type"].startswith("image/jpeg")
    assert replaced.headers["etag"]!=old_tag
    new_tag=replaced.headers["etag"]
    assert ctx.request.get(photo_url,headers={"If-None-Match":new_tag}).status==304
    # A date-only validator must not incorrectly return 304 after replacement.
    assert ctx.request.get(photo_url,headers={"If-Modified-Since":"Wed, 31 Dec 2099 23:59:59 GMT"}).status==200
    assert page.evaluate("""async url=>{const image=await createImageBitmap(await (await fetch(url)).blob());const width=image.width;image.close();return width;}""",photo_url)==1600
    service.get_by_role("link",name="Edit").click()
    page.locator("[data-remove-image]").check()
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    expect(service.locator("[data-service-thumbnail]")).to_have_count(0)
    deleted=ctx.request.get(photo_url,headers={"If-None-Match":new_tag})
    assert deleted.status==404
    assert "no-store" in deleted.headers.get("cache-control","")
    print("PASS: alteration photo conditional cache, anonymous denial, replacement and removal")
    service.get_by_role("link",name="Edit").click()
    page.locator('input[name="image"]').set_input_files({"name":"service.png","mimeType":"image/png","buffer":png})
    page.locator("[data-alteration-save]").click()
    expect(page).to_have_url(BASE+"/alteration-master")
    assert ctx.request.get(photo_url).status==200
    assert page.goto(BASE+"/materials/edit").status==200
    page.locator("#Name").fill("CI image material")
    page.locator("#NameAr").fill("مادة اختبار الصورة")
    page.locator("#CategoryId").select_option(index=1)
    page.locator("#BaseUnitId").select_option(index=1)
    page.locator("#TrackingType").select_option("1")
    page.locator('input[name="image"]').set_input_files({"name":"material.png","mimeType":"image/png","buffer":png})
    expect(page.locator("[data-single-image-preview]")).to_be_visible()
    page.get_by_role("button",name="Save material").click()
    expect(page).to_have_url(re.compile(BASE+r"/materials\?search="))
    material=page.locator("[data-material-id]").filter(has_text="CI image material")
    thumb=material.locator("[data-material-thumbnail]")
    expect(thumb).to_be_visible()
    assert ctx.request.get(BASE+thumb.get_attribute("src")).status==200
    material.get_by_role("link",name="Edit").click()
    expect(page.locator("[data-single-image-preview]")).to_be_visible()
    page.locator("[data-remove-image]").check()
    page.get_by_role("button",name="Save material").click()
    expect(page).to_have_url(re.compile(BASE+r"/materials\?search="))
    expect(material.locator("[data-material-thumbnail]")).to_have_count(0)
    material.get_by_role("link",name="Edit").click()
    page.locator('input[name="image"]').set_input_files({"name":"material.png","mimeType":"image/png","buffer":png})
    page.get_by_role("button",name="Save material").click()
    expect(page).to_have_url(re.compile(BASE+r"/materials\?search="))
    expect(material.locator("[data-material-thumbnail]")).to_be_visible()
    ctx.close()
    browser.close()
print("PASS: standalone Alteration Master, 14 drafts, independent multi-measurement create/edit/remove, variable price and mobile form")
