"""Original gallery acceptance using real V2 HTTPS routes and disposable fixture products."""
import hashlib
import json
import os
from collections import defaultdict
from pathlib import Path
from verify_originals import PHOTO_COUNT
from playwright.sync_api import sync_playwright, expect

BASE = "https://127.0.0.1:5443"
report=json.loads((Path(os.environ["IBDAA_ORIGINAL_PACKAGE"])/"report.json").read_text())
groups=defaultdict(list)
for item in report["records"]:
    if item["product_code"]:
        groups[item["product_code"]].append(item)
assert len(groups)==45 and sum(map(len,groups.values()))==PHOTO_COUNT

with sync_playwright() as pw:
    browser=pw.chromium.launch()
    def session(username):
        ctx=browser.new_context(ignore_https_errors=True)
        page=ctx.new_page()
        page.goto(BASE+"/login")
        token=page.locator("#loginForm input[name=__RequestVerificationToken]").input_value()
        response=ctx.request.post(BASE+"/login",form={
            "UserName":username,"Password":os.environ["IBDAA_CATALOGUE_CI_LOGIN"],
            "__RequestVerificationToken":token},max_redirects=0)
        assert response.status==302,username
        return ctx,page

    owner,page=session("catalogue-owner")
    cashier,pos=session("ci-cashier")
    verified=0
    sample=None
    for code,items in sorted(groups.items()):
        assert page.goto(BASE+"/products?search="+code).status==200
        row=page.get_by_role("row").filter(has_text=code)
        expect(row).to_have_count(1)
        row.get_by_role("link",name="Edit",exact=True).click()
        product=json.loads(page.locator("[data-editor-state]").text_content())["form"]
        assert product["code"]==code and len(product["images"])==len(items)
        by_order={item["display_order"]:item for item in items}
        listing=cashier.request.get(BASE+"/pos/booking-products",params={"search":code})
        assert listing.status==200
        results=listing.json()
        assert len(results)==1 and results[0]["id"]==product["id"],code
        for image in product["images"]:
            item=by_order.pop(image["displayOrder"])
            assert image["isActive"] and image["isPrimary"]==item["primary_candidate"]
            args="?id="+str(product["id"])+"&imageId="+str(image["id"])
            for ctx,path in ((owner,"/products/gallery-image"),(cashier,"/pos/product-photo")):
                response=ctx.request.get(BASE+path+args)
                assert response.status==200 and response.headers.get("content-type","").startswith("image/webp"),(code,path,response.status)
                assert hashlib.sha256(response.body()).hexdigest()==item["sha256"],(code,path)
                response.dispose()
            if image["isPrimary"]:
                assert results[0]["imageId"]==image["id"]
                if sample is None: sample=(code,args)
            verified+=1
        assert not by_order
    assert verified==PHOTO_COUNT and sample
    code,args=sample
    assert pos.goto(BASE+"/pos").status==200
    pos.locator("#product-search").fill(code)
    tile=pos.locator(".fresh-product-tile").filter(has_text=code)
    expect(tile).to_have_count(1)
    expect(tile.locator("img")).to_be_visible()
    pos.wait_for_function("img => img.complete && img.naturalWidth > 0",arg=tile.locator("img").element_handle())
    assert cashier.request.get(BASE+"/products/gallery-image"+args,max_redirects=0).status==403
    anonymous=browser.new_context(ignore_https_errors=True)
    assert anonymous.request.get(BASE+"/pos/product-photo"+args,max_redirects=0).status==302
    print(f"V2 ORIGINAL GALLERY ACCEPTANCE PASS: {PHOTO_COUNT} byte-identical photos via both authorized routes, 45 primary mappings, actual POS image decode and access restrictions")
    browser.close()
