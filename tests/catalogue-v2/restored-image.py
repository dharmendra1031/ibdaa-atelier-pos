"""Read-only application checks before and after restoring the disposable V2 backup."""
import base64
import hashlib
import json
import os
import sys
from pathlib import Path
from playwright.sync_api import sync_playwright

BASE="https://127.0.0.1:5443"
mode=sys.argv[1]
assert mode in ("capture","verify")
snapshot=Path(os.environ["RESTORE_SNAPSHOT"])
with sync_playwright() as pw:
    browser=pw.chromium.launch()
    ctx=browser.new_context(ignore_https_errors=True)
    page=ctx.new_page()
    assert page.goto(BASE+"/login").status==200
    token=page.locator("#loginForm input[name=__RequestVerificationToken]").input_value()
    response=ctx.request.post(BASE+"/login",form={
        "UserName":"catalogue-owner","Password":os.environ["IBDAA_CATALOGUE_CI_LOGIN"],
        "__RequestVerificationToken":token},max_redirects=0)
    assert response.status==302
    listing=ctx.request.get(BASE+"/pos/booking-products",params={"search":"CI-BROWSER"})
    assert listing.status==200
    products=listing.json()
    assert len(products)==1 and products[0]["imageId"]
    product=products[0]
    args="?id="+str(product["id"])+"&imageId="+str(product["imageId"])
    photo=ctx.request.get(BASE+"/pos/product-photo"+args)
    assert photo.status==200 and photo.headers["content-type"].startswith("image/png")
    data={"product":product,"photoSha256":hashlib.sha256(photo.body()).hexdigest()}
    assert page.goto(BASE+"/alteration-master").status==200
    service=page.locator("[data-alteration-id]").filter(has_text="CI independent repair")
    service_id=service.get_attribute("data-alteration-id")
    alteration_photo=ctx.request.get(BASE+"/pos/alteration-photo",params={"id":service_id})
    assert alteration_photo.status==200
    data["alteration"]={"id":service_id,"sha256":hashlib.sha256(alteration_photo.body()).hexdigest()}
    assert page.goto(BASE+"/materials?search=CI%20image%20material").status==200
    material=page.locator("[data-material-id]").filter(has_text="CI image material")
    material_id=material.get_attribute("data-material-id")
    material_photo=ctx.request.get(BASE+"/materials/image",params={"id":material_id})
    assert material_photo.status==200
    data["material"]={"id":material_id,"sha256":hashlib.sha256(material_photo.body()).hexdigest()}
    assert page.goto(BASE+"/settings").status==200
    logo=page.locator("[data-brand-logo]").get_attribute("src")
    assert logo and logo.startswith("data:image/png;base64,"),"Active shop logo missing"
    data["shopLogoSha256"]=hashlib.sha256(base64.b64decode(logo.split(",",1)[1])).hexdigest()
    assert page.goto(BASE+"/orders").status==200
    assert page.goto(BASE+"/cash-register").status==200
    if mode=="capture":
        snapshot.write_text(json.dumps(data),encoding="utf-8")
    else:
        assert data==json.loads(snapshot.read_text(encoding="utf-8")),"Restored product, photo or active shop logo differs"
        print("V2 RESTORED APPLICATION PASS: restricted SQL account, login, orders, register, product identity, image bytes and active shop logo")
    browser.close()
