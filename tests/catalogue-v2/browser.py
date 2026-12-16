"""Real Chromium catalogue acceptance against the disposable V2 application."""
import base64
import os
import re
from urllib.parse import parse_qsl, urlencode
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
        sec=page.get_by_role("heading", name=name, exact=True).locator("..")
        panel=sec.locator(":scope > details[data-editor-panel]")
        if panel.count() and panel.get_attribute("open") is None:
            panel.locator(":scope > summary").click()
        return sec
    def save(path):
        page.locator("[data-editor-save]").click()
        expect(page).to_have_url(re.compile(re.escape(BASE + path) + r"(?:\?.*)?$"))
        expect(page.locator("dialog[open]")).to_have_count(0)
    def select_field(section_locator, label):
        return section_locator.locator("label").filter(has=page.locator("span.form-label").get_by_text(label, exact=True)).locator("select")
    def check_dialog_actions(tab, dialog, actions):
        original = tab.viewport_size
        try:
            for width, height in ((800, 600), (390, 844)):
                tab.set_viewport_size({"width": width, "height": height})
                for action in actions:
                    expect(tab.locator(action)).to_be_visible()
                    assert tab.locator(action).evaluate("""(button, selector) => {
                        const b = button.getBoundingClientRect();
                        const d = document.querySelector(selector).getBoundingClientRect();
                        return b.width > 0 && b.height > 0 &&
                            b.top >= Math.max(0, d.top) - 1 &&
                            b.bottom <= Math.min(innerHeight, d.bottom) + 1 &&
                            b.left >= Math.max(0, d.left) - 1 &&
                            b.right <= Math.min(innerWidth, d.right) + 1;
                    }""", dialog), f"{action} outside dialog at {width}x{height}"
        finally:
            tab.set_viewport_size(original)
    goto("/login")
    # Native login: inline error on failure; direct navigation on success, without feedback dialogs.
    page.locator("#UserName").fill("catalogue-owner")
    page.locator("#Password").fill("CI-invalid-password")
    page.locator("#loginForm button[type=submit]").click()
    expect(page.locator("#login-error")).to_contain_text("Invalid username or password.")
    expect(page).to_have_url(BASE + "/login")
    expect(page.locator("#Password")).to_have_value("")
    expect(page.locator("dialog[open]")).to_have_count(0)
    page.locator("#UserName").fill("catalogue-owner")
    page.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    page.locator("#loginForm button[type=submit]").click()
    expect(page).to_have_url(BASE + "/dashboard", timeout=15000)
    expect(page.locator("dialog[open]")).to_have_count(0)
    print("PASS: native login inline error and direct dashboard without extra popup")
    # Verify explicit negotiation on HTTPS; the test client decodes responses.
    import gzip
    import ssl
    from urllib.request import Request, urlopen
    raw_tls=ssl._create_unverified_context() # disposable localhost certificate only
    script_url=BASE+"/js/fresh-booking.js"
    def fetch_script(encoding):
        with urlopen(Request(script_url,headers={"Accept-Encoding":encoding}),context=raw_tls,timeout=15) as response:
            return response.headers,response.read()
    identity_headers,identity_script=fetch_script("identity")
    gzip_headers,gzip_script=fetch_script("gzip")
    assert not identity_headers.get("Content-Encoding")
    assert gzip_headers.get("Content-Encoding")=="gzip"
    assert "accept-encoding" in gzip_headers.get("Vary","").lower()
    assert gzip.decompress(gzip_script)==identity_script
    assert len(gzip_script)<len(identity_script)
    print(f"POS SCRIPT COMPRESSION: identity_bytes={len(identity_script)} gzip_bytes={len(gzip_script)}")
    for catalogue_path in ("/pos/booking-categories","/pos/booking-products?search="):
        plain=ctx.request.get(BASE+catalogue_path,headers={"Accept-Encoding":"identity"})
        compressed=ctx.request.get(BASE+catalogue_path,headers={"Accept-Encoding":"gzip"})
        assert plain.status==compressed.status==200
        assert not plain.headers.get("content-encoding")
        assert compressed.headers.get("content-encoding")=="gzip"
        assert "accept-encoding" in compressed.headers.get("vary","").lower()
        assert "no-store" in compressed.headers.get("cache-control","")
        assert plain.json()==compressed.json()
    for uncompressed_path in ("/pos","/login","/pos/booking-customers?search=55501235&channel=1","/pos/booking-products?search=CI-TAILOR-SIMPLE"):
        uncompressed=ctx.request.get(BASE+uncompressed_path,headers={"Accept-Encoding":"gzip, br"})
        assert not uncompressed.headers.get("content-encoding"),uncompressed_path
    print("PASS: scoped HTTPS compression, unchanged catalogue JSON, no compression on sensitive or filtered responses")
    # Force two catalogue pages in the real POS view, without changing database fixtures.
    layout_seed = ctx.request.get(BASE+"/pos/booking-products?search=").json()[0]
    layout_rows = [dict(layout_seed,id=900000+i,imageId=None,code="CI-LAYOUT-"+str(i),
                        name="Layout product "+str(i),nameAr="منتج "+str(i)) for i in range(36)]
    layout_next = [dict(layout_seed,id=900100,imageId=None,code="CI-LAYOUT-NEXT",name="Next page product")]
    layout_tab = ctx.new_page()
    def layout_catalogue(route):
        route.fulfill(json=layout_next if "before=" in route.request.url else layout_rows)
    layout_tab.route("**/pos/booking-products?*",layout_catalogue)
    assert layout_tab.goto(BASE+"/pos",wait_until="domcontentloaded").status == 200
    expect(layout_tab.locator("#product-grid .fresh-product-tile")).to_have_count(36)
    expect(layout_tab.locator("#more-products")).to_be_enabled()
    for direction in ("ltr","rtl"):
        layout_tab.evaluate("(direction)=>document.documentElement.dir=direction",direction)
        for width,height in ((1100,680),(1366,768),(1440,900),(390,844),(320,640)):
            layout_tab.set_viewport_size({"width":width,"height":height})
            if width<1100:
                layout_tab.locator("#more-products").scroll_into_view_if_needed()
            else:
                layout_tab.evaluate("window.scrollTo(0,0)")
                layout_tab.locator(".fresh-product-scroll").evaluate("(el)=>el.scrollTop=el.scrollHeight")
            assert layout_tab.evaluate("""() => {
                const scroll=document.querySelector('.fresh-product-scroll'), grid=document.querySelector('#product-grid');
                const panel=document.querySelector('.fresh-pos-products').getBoundingClientRect();
                const next=document.querySelector('#more-products'), b=next.getBoundingClientRect(), g=grid.getBoundingClientRect();
                return !scroll.contains(next) && b.width>0 && b.height>0 &&
                    b.top>=Math.max(0,panel.top)-1 && b.bottom<=Math.min(innerHeight,panel.bottom)+1 &&
                    b.left>=Math.max(0,panel.left)-1 && b.right<=Math.min(innerWidth,panel.right)+1 &&
                    scroll.scrollWidth<=scroll.clientWidth+1 &&
                    Array.from(grid.querySelectorAll('.fresh-product-tile')).every(tile=>{
                        const r=tile.getBoundingClientRect();return r.left>=g.left-1 && r.right<=g.right+1;
                    });
            }"""), f"Catalogue pagination or cards clipped at {width}x{height} {direction}"
    layout_tab.set_viewport_size({"width":1366,"height":768})
    layout_tab.evaluate("document.documentElement.dir='ltr'")
    layout_tab.locator("#more-products").click()
    expect(layout_tab.locator("#product-grid .fresh-product-tile")).to_have_count(1)
    expect(layout_tab.locator("#previous-products")).to_be_visible()
    layout_tab.locator("#previous-products").click()
    expect(layout_tab.locator("#product-grid .fresh-product-tile")).to_have_count(36)
    layout_tab.close()
    print("PASS: POS catalogue pagination and card bounds across desktop/mobile widths and both layout directions")
    desktop_nav=page.locator(".fresh-app-sidebar [data-fresh-navigation]")
    expect(desktop_nav.locator('a[data-module="alteration-booking"]')).to_have_count(0)
    for module in ("pos","orders","payments","production"):
        expect(desktop_nav.locator(f'a[data-module="{module}"]')).to_be_visible()
        expect(desktop_nav.locator(f'a[data-module="{module}"]')).to_have_count(1)
    expect(page.locator("[data-dashboard-all-orders]")).to_have_attribute("href", "/orders")
    expect(page.locator("[data-dashboard-followup]")).to_have_attribute("href", "/reports")
    print("PASS: direct daily navigation and authorized dashboard shortcuts")
    goto("/customers?search=5550123")
    expect(page.locator("tbody")).to_contain_text("+96555501235")
    goto("/customers/create")
    expect(page.locator("#CountryCode")).to_have_value("KW")
    expect(page.locator("#Name")).to_be_visible()
    expect(page.locator("#Area")).not_to_be_visible()
    expect(page.locator("#NameAr")).not_to_be_visible()
    page.locator("#CountryCode").select_option("SA")
    expect(page.locator("#House")).to_be_visible()
    expect(page.locator("#ShortAddress")).to_have_attribute("required", "")
    page.locator("#CountryCode").select_option("OM")
    expect(page.locator("#NationalId")).to_be_visible()
    expect(page.locator("#NationalId")).to_have_attribute("required", "")
    expect(page.locator("#ShortAddress")).not_to_be_visible()
    print("PASS: customer register partial lookup and country-specific create fields")
    goto("/settings?section=payments")
    methods=page.locator('form[data-setup="payment-methods"]')
    expect(methods.locator('input[type=checkbox]:checked')).to_have_count(6)
    methods.locator('#payment-method-3').uncheck()
    methods.locator('#payment-method-5').uncheck()
    with page.expect_navigation(wait_until="domcontentloaded"):
        methods.get_by_role("button",name="Save payment methods").click()
    expect(methods.locator('input[type=checkbox]:checked')).to_have_count(4)
    expect(page.locator("dialog[open]")).to_have_count(0)
    goto("/pos")
    expect(page.locator('a[href="/alteration-booking"]')).to_have_count(0)
    assert page.locator("#checkout-method option").evaluate_all("(options)=>options.map(o=>o.value)") == ["","1","2","4","6","0"]
    assert page.locator("#second-method option").evaluate_all("(options)=>options.map(o=>o.value)") == ["","1","2","4","6"]
    print("PASS: admin payment switches control both checkout selectors")
    goto("/users?create=true")
    editor = page.locator('[data-user-editor="true"]')
    expect(editor).to_be_visible()
    editor.locator('select[name="role"]').select_option("2")
    editor.locator("[data-permission-all]").click()
    assert editor.locator('input[name="permissions"]:checked').count() == 28
    assert editor.locator('input[name="grantable"]:checked').count() == 0
    editor.locator("[data-permission-clear]").click()
    assert editor.locator('input[name="permissions"]:checked').count() == 0
    editor.locator('select[name="role"]').select_option("5")
    expect(editor.locator("[data-permission-count]")).to_have_text("2 of 2 selected")
    assert editor.locator('input[name="permissions"]:enabled').count() == 2
    editor.locator("[data-permission-clear]").click()
    editor.locator("[data-permission-all]").click()
    expect(editor.locator("[data-permission-count]")).to_have_text("2 of 2 selected")
    assert editor.locator('input[name="grantable"]:enabled').count() == 0
    for field, value in {"code":"CI-BR-USER","name":"Browser Tailor","nameAr":"خياط المتصفح","mobile":"+96555501345","userName":"ci-browser-tailor","password":os.environ["IBDAA_CATALOGUE_CI_LOGIN"]}.items():
        editor.locator('input[name="'+field+'"]').fill(value)
    editor.get_by_role("button",name="Save employee",exact=True).click()
    expect(page).to_have_url(BASE+"/users")
    expect(page.locator("dialog[open]")).to_have_count(0)
    row=page.get_by_role("row").filter(has_text="CI-BR-USER")
    row.get_by_role("link",name="Manage",exact=True).click()
    editor=page.locator('[data-user-editor="true"]')
    expect(editor.locator('input[name="name"]')).to_have_value("Browser Tailor")
    expect(editor.locator("[data-permission-count]")).to_have_text("2 of 2 selected")
    staff_fields = parse_qsl(editor.evaluate("(form) => new URLSearchParams(new FormData(form)).toString()"), keep_blank_values=True)
    for endpoint, error in (("/users/save","Invalid employee form."),("/users/permissions","Invalid permission selection.")):
        for field, invalid_bits in (("permissions",[3]),("permissions",[8192,8192]),("permissions",[1<<29]),("grantable",[0])):
            invalid_form = [(key,value) for key,value in staff_fields if key != field] + [(field,str(bit)) for bit in invalid_bits]
            rejected = ctx.request.post(BASE+endpoint,data=urlencode(invalid_form),headers={"Content-Type":"application/x-www-form-urlencoded"},max_redirects=0)
            assert rejected.status == 400 and error in rejected.text(), (endpoint,field,invalid_bits,rejected.status)
    editor.locator('input[name="name"]').fill("Browser Tailor Edited")
    editor.get_by_role("button",name="Save employee",exact=True).click()
    expect(page).to_have_url(BASE+"/users")
    expect(page.locator("dialog[open]")).to_have_count(0)
    expect(page.get_by_role("row").filter(has_text="CI-BR-USER")).to_contain_text("Browser Tailor Edited")


    assert not errors, errors
    print("PASS: User Master browser create/edit, role limits, Select all, Clear all, no implicit delegation")
    goto("/users?search=CI-NO-SUCH-EMPLOYEE-999")
    expect(page.locator("[data-staff-empty]")).to_contain_text("No matching employees")
    page.locator('[data-module="measurement-master"]:visible').click()
    expect(page).to_have_url(BASE+"/measurement-master")
    page.get_by_label("English name",exact=True).fill("Length")
    page.get_by_label("Arabic name",exact=True).fill("الطول")
    page.get_by_role("button",name="Save measurement",exact=True).click()
    expect(page.locator("[data-master-measurement]").filter(has_text="Length").filter(has_text="الطول")).to_have_count(1)
    for query in ("lEnGtH", "الطول"):
        page.locator("#measurement-search").fill(query)
        page.locator('form[action="/measurement-master"][method="get"]').get_by_role("button",name="Search",exact=True).click()
        expect(page.locator("[data-master-measurement]").filter(has_text="Length").filter(has_text="الطول")).to_have_count(1)
    page.locator("#measurement-search").fill("CI-NO-MEASUREMENT-999")
    page.locator('form[action="/measurement-master"][method="get"]').get_by_role("button",name="Search",exact=True).click()
    expect(page.locator("[data-master-measurement]")).to_have_count(0)
    expect(page.get_by_text("No matching measurements",exact=True)).to_be_visible()
    page.get_by_role("link",name="Clear",exact=True).click()
    expect(page).to_have_url(BASE+"/measurement-master")
    expect(page.locator("[data-master-measurement]").filter(has_text="Length").filter(has_text="الطول")).to_have_count(1)
    goto("/categories/create")
    expect(page.locator("[data-editor-save]")).to_be_enabled()
    basic = section("Basic details")
    basic.get_by_label("English name", exact=True).fill("Browser Category")
    basic.get_by_label("Arabic name", exact=True).fill("فئة المتصفح")
    sec = section("Default measurements")
    expect(sec.get_by_role("checkbox",name="Chest",exact=True)).to_have_count(1)
    expect(sec.get_by_role("button",name="New measurement",exact=True)).to_have_count(1)
    search=sec.locator("[data-measurement-search]")
    search.fill("lEnGtH")
    expect(sec.get_by_role("checkbox",name="Length",exact=True)).to_be_visible()
    expect(sec.get_by_role("checkbox",name="Chest",exact=True)).to_have_count(0)
    search.fill("الطول")
    sec.get_by_role("checkbox",name="Length",exact=True).check()
    expect(sec.get_by_role("checkbox",name="Length",exact=True)).to_be_checked()
    expect(search).to_have_value("الطول")
    sec.locator("[data-measurement-clear-search]").click()
    expect(search).to_have_value("")
    sec.locator("[data-measurement-selected-filter]").click()
    expect(sec.get_by_role("checkbox",name="Length",exact=True)).to_be_checked()
    expect(sec.get_by_role("checkbox",name="Chest",exact=True)).to_have_count(0)
    sec.locator("[data-measurement-selected-filter]").click()
    expect(sec.get_by_role("checkbox",name="Chest",exact=True)).to_be_visible()
    measurement = sec.locator("[data-measurement-row]")
    expect(measurement).to_contain_text("Length")
    expect(measurement.get_by_label("Code", exact=True)).to_have_count(0)
    expect(measurement.locator("details")).not_to_have_attribute("open", "")
    expect(measurement.get_by_label("Required",exact=True)).to_be_visible()
    measurement.locator("summary").click()
    select_field(sec, "Measurement method").select_option("2")
    sec.get_by_label("Minimum", exact=True).fill("10")
    sec.get_by_label("Maximum", exact=True).fill("200")
    sec.get_by_role("checkbox",name="Length",exact=True).uncheck()
    expect(sec.locator("[data-measurement-row]")).to_have_count(0)
    sec.get_by_role("checkbox",name="Length",exact=True).check()
    expect(sec.locator("[data-measurement-row]")).to_have_count(1)
    # A temporary deselection must not discard edited category mapping settings.
    measurement=sec.locator("[data-measurement-row]")
    if measurement.locator("details").get_attribute("open") is None:
        measurement.locator("summary").click()
    expect(select_field(measurement,"Measurement method")).to_have_value("2")
    expect(measurement.get_by_label("Minimum",exact=True)).to_have_value("10")
    expect(measurement.get_by_label("Maximum",exact=True)).to_have_value("200")
    sec.get_by_role("button",name="New measurement",exact=True).click()
    draft=sec.locator('[data-measurement-row="null"]')
    draft.get_by_label("English measurement name",exact=True).fill("CI Browser cuff")
    draft.get_by_label("Arabic measurement name",exact=True).fill("كفة اختبار المتصفح")
    expect(draft.get_by_label("Input type",exact=True)).to_have_value("1")
    expect(draft.get_by_label("Code",exact=True)).to_have_count(0)
    save("/categories")
    goto("/measurement-master?search=CI%20Browser%20cuff")
    expect(page.locator("[data-master-measurement]")).to_have_count(1)
    # Creating the same bilingual identity again through the master must reuse it.
    page.get_by_label("English name",exact=True).fill("ci browser cuff")
    page.get_by_label("Arabic name",exact=True).fill("كفة اختبار المتصفح")
    page.get_by_role("button",name="Save measurement",exact=True).click()
    expect(page).to_have_url(BASE+"/measurement-master")
    goto("/measurement-master?search=CI%20Browser%20cuff")
    expect(page.locator("[data-master-measurement]")).to_have_count(1)
    goto("/categories")
    row = page.get_by_role("row").filter(has_text="Browser Category")
    row.get_by_role("link", name="New product", exact=True).click()
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    goto("/categories")
    row = page.get_by_role("row").filter(has_text="Browser Category")
    row.get_by_role("link", name="Edit", exact=True).click()
    sec = section("Default measurements")
    expect(sec.locator("[data-measurement-row]")).to_have_count(2)
    expect(sec.locator("[data-measurement-row]").filter(has_text="CI Browser cuff")).to_have_count(1)
    length=sec.locator("[data-measurement-row]").filter(has_text="Length")
    length.locator("summary").click()
    expect(select_field(length, "Measurement method")).to_have_value("2")
    expect(length.get_by_label("Minimum", exact=True)).to_have_value("10")
    expect(length.get_by_label("Maximum", exact=True)).to_have_value("200")
    section("Basic details").get_by_label("English name", exact=True).fill("Browser Category Edited")
    save("/categories")
    goto("/products/create")
    expect(page.locator('[data-editor-panel="sizes"]')).not_to_have_attribute("open", "")
    expect(page.locator('[data-editor-panel="optional"]')).not_to_have_attribute("open", "")
    basic = section("Basic details")
    select_field(basic, "Category").select_option(label="Browser Category Edited")
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    expect(page.locator('[data-editor-panel="measurements"]')).not_to_have_attribute("open", "")
    sec = section("Product measurements")
    expect(sec.get_by_role("button",name="Add category defaults",exact=True)).to_be_disabled()
    search=sec.locator("[data-measurement-search]")
    search.fill("CI Browser cuff")
    expect(sec.get_by_role("checkbox",name="CI Browser cuff",exact=True)).to_be_checked()
    sec.get_by_role("checkbox",name="CI Browser cuff",exact=True).uncheck()
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length")
    sec.get_by_role("checkbox",name="CI Browser cuff",exact=True).check()
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    sec.get_by_role("checkbox",name="CI Browser cuff",exact=True).uncheck()
    search.fill("")
    expect(sec.locator("[data-measurement-row]")).to_contain_text("Length")
    sec.locator("[data-measurement-row] summary").click()
    expect(select_field(sec, "Measurement method")).to_have_value("2")
    expect(sec.get_by_label("Minimum", exact=True)).to_have_value("10")
    expect(sec.get_by_label("Maximum", exact=True)).to_have_value("200")
    basic.locator('[data-editor-panel="optional"] > summary').click()
    basic.get_by_label("Product code", exact=True).fill("CI-BROWSER")
    basic.get_by_label("English name", exact=True).fill("Browser Product")
    basic.get_by_label("Arabic name", exact=True).fill("منتج المتصفح")
    basic.get_by_label("Price (KWD)", exact=True).fill("12.500")
    basic.get_by_label("Production minutes", exact=True).fill("45")
    expect(basic.get_by_label("Active", exact=True)).to_be_checked()
    sizes = section("Sizes")
    sizes.get_by_label("Size required", exact=True).check()
    page.locator("[data-editor-save]").click()
    expect(sizes.locator("[data-product-error]")).to_contain_text("Select at least one active option")
    expect(page).to_have_url(BASE+"/products/create")
    sizes.get_by_label("Search sizes",exact=True).fill("M")
    sizes.get_by_role("checkbox",name="M",exact=True).check()
    expect(sizes.get_by_role("checkbox",name="M",exact=True)).to_be_checked()
    sizes.get_by_label("Search sizes",exact=True).fill("")
    # The disposable fixture may have only M. Verify deselection and reselection
    # without assuming another size exists. When one exists, test both together.
    other=sizes.locator("[data-option-choice]:not(:checked)")
    if other.count():
        other_id=other.first.get_attribute("data-option-choice")
        second=sizes.locator(f'[data-option-choice="{other_id}"]')
        second.check()
        expect(sizes.locator("[data-option-choice]:checked")).to_have_count(2)
        second.uncheck()
    sizes.get_by_role("checkbox",name="M",exact=True).uncheck()
    expect(sizes.locator("[data-option-choice]:checked")).to_have_count(0)
    sizes.get_by_role("checkbox",name="M",exact=True).check()
    expect(sizes.locator("[data-option-choice]:checked")).to_have_count(1)
    expect(page.locator('[data-editor-panel="sizes"]')).to_have_attribute("open", "")
    sizes.get_by_role("button", name="Create new", exact=True).click()
    sizes.locator(":scope > details[data-editor-panel] > summary").click()
    expect(page.locator('[data-editor-panel="sizes"]')).not_to_have_attribute("open", "")
    page.locator("[data-editor-save]").click()
    expect(page.locator('[data-editor-panel="sizes"]')).to_have_attribute("open", "")
    expect(page).to_have_url(BASE+"/products/create")
    sizes.get_by_role("button", name="Remove from this form", exact=True).last.click()
    colours = section("Colours")
    colours.get_by_label("Colour required",exact=True).check()
    colours.get_by_label("Search colours",exact=True).fill("Blue")
    colours.get_by_role("checkbox",name="Blue",exact=True).check()
    expect(colours.get_by_role("checkbox",name="Blue",exact=True)).to_be_checked()
    section("Size chart").get_by_label("M Length", exact=True).fill("99")
    page.locator("#newCataloguePhotos").set_input_files({"name": "fixture.png", "mimeType": "image/png", "buffer": PNG})
    expect(page.locator("[data-new-photo-preview] img")).to_have_count(1)
    expect(page.locator("[data-new-photo-preview]")).to_contain_text("fixture.png")
    page.locator("[data-new-photo-preview]").get_by_role("button",name="Remove photo").click()
    expect(page.locator("[data-new-photo-preview] img")).to_have_count(0)
    expect(page.locator("#newCataloguePhotos")).to_have_value("")
    page.locator("#newCataloguePhotos").set_input_files({"name":"fixture.png","mimeType":"image/png","buffer":PNG})
    save("/products")
    row = page.get_by_role("row").filter(has_text="CI-BROWSER")
    expect(row).to_contain_text("12.500")
    page.locator('select[name="categoryId"]').select_option(label="Browser Category Edited")
    page.locator('form[action="/products"][method="get"]').get_by_role("button",name="Search",exact=True).click()
    expect(row).to_contain_text("12.500")
    expect(page.locator('select[name="categoryId"] option:checked')).to_have_text("Browser Category Edited")
    row.get_by_role("link", name="Edit", exact=True).click()
    expect(section("Size chart").get_by_label("M Length", exact=True)).to_have_value("99")
    photo = section("Existing photos").locator("img")
    expect(photo).to_have_count(1)
    photo.scroll_into_view_if_needed()
    page.wait_for_function("img => img.complete && img.naturalWidth > 0", arg=photo.element_handle())
    page.locator("#newCataloguePhotos").set_input_files([{"name":"replacement.png","mimeType":"image/png","buffer":PNG}])
    page.locator('[data-new-photo-primary="0"]').click()
    expect(page.locator("[data-new-primary-photo]")).to_have_value("0")
    section("Basic details").get_by_label("Price (KWD)", exact=True).fill("13.000")
    section("Size chart").get_by_label("M Length", exact=True).fill("100")
    save("/products")
    row = page.get_by_role("row").filter(has_text="CI-BROWSER")
    expect(row).to_contain_text("13.000")
    row.get_by_role("link", name="Edit", exact=True).click()
    expect(section("Size chart").get_by_label("M Length", exact=True)).to_have_value("100")
    photos=section("Existing photos")
    expect(photos.locator("img")).to_have_count(2)
    expect(photos.get_by_label("Primary photo",exact=True).first).not_to_be_checked()
    expect(photos.get_by_label("Primary photo",exact=True).last).to_be_checked()
    # A minimal new product can be saved without opening optional settings or entering a code.
    goto("/products/create")
    basic=section("Basic details")
    select_field(basic,"Category").select_option(label="Browser Category Edited")
    basic.get_by_label("English name",exact=True).fill("CI Auto Code Garment")
    basic.get_by_label("Arabic name",exact=True).fill("ثوب برمز تلقائي")
    basic.get_by_label("Price (KWD)",exact=True).fill("15.000")
    basic.get_by_label("Production minutes",exact=True).fill("45")
    expect(page.locator('[data-editor-panel="optional"]')).not_to_have_attribute("open","")
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    select_field(basic,"Product type").select_option("1")
    select_field(basic,"Product type").select_option("2")
    expect(basic.get_by_label("Production minutes",exact=True)).to_have_value("45")
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    expect(page.get_by_role("heading",name="Size chart",exact=True)).to_have_count(0)
    save("/products")
    goto("/products?search=CI%20Auto%20Code%20Garment")
    auto_row=page.get_by_role("row").filter(has_text="CI Auto Code Garment")
    expect(auto_row).to_contain_text(re.compile(r"P-[0-9A-F]{26}"))
    auto_row.get_by_role("link",name="Edit",exact=True).click()
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    # Reproduce the actual POS product click, not only the service or master form.
    goto("/pos")
    expect(page.locator("#order-channel")).to_have_value("")
    expect(page.locator("#customer-search")).to_be_disabled()
    page.locator("#order-channel").select_option("1")
    expect(page.locator("#customer-search")).to_be_focused()
    page.locator("#product-search").fill("CI-BROWSER")
    tile = page.locator(".fresh-product-tile").filter(has_text="CI-BROWSER")
    expect(tile).to_have_count(1)
    expect(tile.locator("img")).to_be_visible()
    page.wait_for_function("img => img.complete && img.naturalWidth > 0", arg=tile.locator("img").element_handle())
    pos_photo_url=BASE+tile.locator("img").get_attribute("src")
    pos_photo=ctx.request.get(pos_photo_url)
    assert pos_photo.status==200
    assert "private" in pos_photo.headers["cache-control"] and "must-revalidate" in pos_photo.headers["cache-control"]
    photo_tag=pos_photo.headers["etag"]
    cached_photo=ctx.request.get(pos_photo_url,headers={"If-None-Match":photo_tag})
    assert cached_photo.status==304 and cached_photo.body()==b""
    anonymous_photo_ctx=browser.new_context(ignore_https_errors=True)
    try:
        denied_photo=anonymous_photo_ctx.request.get(pos_photo_url,headers={"If-None-Match":photo_tag},max_redirects=0)
        assert denied_photo.status in (302,303,307,308,401,403),denied_photo.status
    finally:
        anonymous_photo_ctx.close()
    print("PASS: product photo conditional cache and anonymous denial")
    tile.click()
    expect(page.locator("#item-dialog")).not_to_be_visible()
    expect(page.locator("#customer-search-status")).to_have_text("Please select a customer first.")
    expect(page.locator("#customer-search")).to_be_focused()
    page.locator("#customer-search").fill("+96555501235")
    page.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
    expect(page.locator("#customer-search-status")).to_have_text("")
    with page.expect_response(lambda r: "/pos/booking-item?" in r.url) as response:
        tile.click()
    assert response.value.status == 200
    expect(page.locator("#item-dialog")).to_be_visible()
    expect(page.locator("#line-size")).to_be_visible()
    expect(page.locator("#line-colour")).to_be_visible()
    expect(page.locator("#item-fields input[id^=measurement-]")).to_have_count(1)
    expect(page.locator("#line-size option:checked")).to_have_text("M")
    expect(page.locator("#line-colour option:checked")).to_have_text("Blue")
    expect(page.locator("#item-fields input[id^=measurement-]")).to_have_value("100")
    expect(page.locator("#item-fields input[id^=measurement-]")).to_have_attribute("inputmode","decimal")
    expect(page.locator("#item-fields input[id^=measurement-]")).to_have_attribute("step","0.01")
    expect(page.locator('#item-fields svg[data-measurement-guide="length"]')).to_be_visible()
    expect(page.locator("#item-fields .fresh-guide-caption")).to_have_text("Area only")
    expect(page.locator("#line-qty")).to_have_attribute("inputmode","numeric")
    expect(page.locator("#item-error")).to_have_text("")
    expect(page.locator("#add-line")).to_be_enabled()
    check_dialog_actions(page, "#item-dialog", ["#cancel-item", "#add-line"])
    print("PASS: product dialog actions remain within desktop and mobile viewports")
    print("PASS: SIMPLE-03 numeric measurement location cue, existing size suggestion, decimal keypad and mobile dialog")
    page.locator("#cancel-item").click()
    page.locator("#product-search").fill("CI-BAD-CHOICES")
    bad = page.locator(".fresh-product-tile").filter(has_text="CI-BAD-CHOICES")
    expect(bad).to_have_count(1)
    with page.expect_response(lambda r: "/pos/booking-item?" in r.url) as invalid:
        bad.click()
    assert invalid.value.status == 400
    expect(page.locator("#item-error")).to_have_text("Product measurement choices are invalid. Review Product Master.")
    expect(page.locator("#add-line")).to_be_disabled()
    page.locator("#cancel-item").click()
    assert not errors, errors
    print("PASS: browser category create/edit, compact product sections, hidden field validation, reusable options, category defaults, size chart, PNG upload and decoded preview")
    print("PASS: real POS product popup, size chart reload, image decode and invalid imported choice error")
    # Legacy alteration entry is removed from the ordinary catalogue. Keep photo regression on tailoring.
    goto("/products/create")
    basic=section("Basic details")
    assert select_field(basic,"Product type").locator("option").evaluate_all("(options)=>options.map(o=>o.value)")==["1","2"]
    goto("/products?search=CI-RETIRED-ALTER")
    expect(page.get_by_role("row").filter(has_text="CI-RETIRED-ALTER")).to_have_count(0)
    goto("/products?search=CI-TAILOR-SIMPLE")
    page.get_by_role("row").filter(has_text="CI-TAILOR-SIMPLE").get_by_role("link",name="Edit",exact=True).click()
    # MAT-01A: exercise the real owner form, including a mobile edit and one bulk save.
    product_edit_url=page.url
    from urllib.parse import urlparse, parse_qs
    import json
    mapping_id=parse_qs(urlparse(product_edit_url).query)["id"][0]
    goto("/products/material-requirements?product="+mapping_id)
    state=json.loads(page.locator("[data-requirement-state]").text_content())
    assert not state["rows"], "The simple tailoring fixture must start without standard materials."
    fabric_ref=next(m for m in state["materials"] if m["name"]=="CI opening fabric")
    buttons_ref=next(m for m in state["materials"] if m["name"]=="CI mapping buttons")
    for material,quantity in ((fabric_ref,"3.5"),(buttons_ref,"10")):
        page.locator("#material-search").fill(material["code"])
        page.locator("#requirement-material").select_option(str(material["id"]))
        page.locator("[data-requirement-add]").click()
        row=page.locator(f'[data-requirement-row="{material["id"]}"]')
        expect(row).to_contain_text(material["unitCode"])
        row.locator("input").fill(quantity)
    expect(page.locator("[data-requirement-row]")).to_have_count(2)
    original_viewport=page.viewport_size
    page.set_viewport_size({"width":390,"height":844})
    expect(page.locator("[data-requirement-save]")).to_be_enabled()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator("[data-requirement-save]").click()
    expect(page.get_by_role("status").filter(has_text="Material requirements saved.")).to_be_visible()
    persisted=json.loads(page.locator("[data-requirement-state]").text_content())["rows"]
    assert {m["materialId"]:m["quantity"] for m in persisted}=={fabric_ref["id"]:3.5,buttons_ref["id"]:10}
    # Change a mapped value, remove the other material, and persist with one save.
    page.locator(f'[data-requirement-row="{fabric_ref["id"]}"] input').fill("4")
    page.locator(f'[data-requirement-row="{buttons_ref["id"]}"]').get_by_role("button",name="Remove").click()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator("[data-requirement-save]").click()
    persisted=json.loads(page.locator("[data-requirement-state]").text_content())["rows"]
    assert len(persisted)==1 and persisted[0]["materialId"]==fabric_ref["id"] and persisted[0]["quantity"]==4
    # Restore the empty fixture before unrelated downstream booking tests.
    page.locator("[data-requirement-row]").get_by_role("button",name="Remove").click()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator("[data-requirement-save]").click()
    expect(page.locator("[data-requirement-empty]")).to_be_visible()
    assert json.loads(page.locator("[data-requirement-state]").text_content())["rows"]==[]
    page.set_viewport_size(original_viewport)
    assert page.goto(product_edit_url,wait_until="domcontentloaded").status==200
    print("PASS: MAT-01A owner browser search, unit, bulk save, edit, remove, empty mapping and mobile viewport")
    # MAT-01B: same editor embedded in the product form; no second save action.
    expect(page.locator("[data-inline-materials]")).to_be_visible()
    expect(page.locator("[data-requirement-save]")).to_have_count(0)
    for material,quantity in ((fabric_ref,"3.5"),(buttons_ref,"10")):
        page.locator("#material-search").fill(material["code"])
        page.locator("#requirement-material").select_option(str(material["id"]))
        page.locator("[data-requirement-add]").click()
        page.locator(f'[data-requirement-row="{material["id"]}"] input').fill(quantity)
    name_input=page.locator('[data-field-key="name"]').first
    previous_name=name_input.input_value()
    name_input.fill(previous_name+" mapped")
    save("/products")
    assert page.goto(product_edit_url,wait_until="domcontentloaded").status==200
    expect(page.locator('[data-field-key="name"]').first).to_have_value(previous_name+" mapped")
    saved_materials=json.loads(page.locator("[data-requirement-state]").text_content())["rows"]
    assert {m["materialId"]:m["quantity"] for m in saved_materials}=={fabric_ref["id"]:3.5,buttons_ref["id"]:10}
    # Restore the simple product for later POS and photo acceptance.
    page.locator('[data-field-key="name"]').first.fill(previous_name)
    for _ in range(2):
        page.locator("[data-requirement-row]").first.get_by_role("button",name="Remove").click()
    save("/products")
    assert page.goto(product_edit_url,wait_until="domcontentloaded").status==200
    expect(page.locator("[data-requirement-empty]")).to_be_visible()
    print("PASS: MAT-01B one product save persists name and materials; empty mapping restored")
    page.locator("#newCataloguePhotos").set_input_files({"name":"job-reference.png","mimeType":"image/png","buffer":PNG})
    save("/products")
    # Use separate authenticated browser sessions and real saved V2 data.
    def role_session(username):
        session = browser.new_context(ignore_https_errors=True, viewport={"width": 1440, "height": 1000})
        tab = session.new_page()
        tab.on("pageerror", lambda e: errors.append(str(e)))
        assert tab.goto(BASE + "/login").status == 200
        token = tab.locator("#loginForm input[name=__RequestVerificationToken]").input_value()
        credentials = {"UserName": username, "Password": os.environ["IBDAA_CATALOGUE_CI_LOGIN"],
            "__RequestVerificationToken": token}
        result = session.request.post(BASE + "/login", form=credentials, max_redirects=0, timeout=15000)
        # All disposable CI browsers share one IP; the actual app permits ten logins per minute.
        # Retry once ONLY on HTTP 429 after a full window. Do not relax authentication.
        if result.status == 429:
            print("CI login rate limit reached; allow one fixed window to renew: " + username, flush=True)
            import time
            time.sleep(61)
            result = session.request.post(BASE + "/login", form=credentials, max_redirects=0, timeout=15000)
        assert result.status == 302, f"Authentication failed: {username}, HTTP {result.status}"
        return session, tab

    owner_ctx = ctx

    # Exercise the real booked measurement form in a phone-size browser in both languages.
    measurement_ctx, measurement_tab = role_session("ci-tailor-edited")
    try:
        measurement_tab.set_viewport_size({"width": 390, "height": 844})
        assert measurement_tab.goto(BASE + "/production?search=CI-DJ&scope=1").status == 200
        measurement_row = measurement_tab.locator('tr[data-job-invoice]').filter(has_text="CI-DJ")
        expect(measurement_row).to_have_count(1)
        measurement_row.get_by_role("link", name="Job card", exact=True).click()
        measurement_url = measurement_tab.url
        correction = measurement_tab.locator("form[data-measurement-correction]")
        expect(correction).to_have_count(1)
        correction.locator("..").locator("summary").click()
        expect(correction.locator('input[name="value"]')).to_have_value("101")
        correction.locator('input[name="value"]').fill("102.25")
        correction.locator('input[name="reason"]').fill("CI mobile measurement correction")
        button = correction.get_by_role("button", name="Save measurement")
        button.scroll_into_view_if_needed()
        assert button.evaluate("(el) => { const b=el.getBoundingClientRect(); return b.width>0 && b.left>=-1 && b.right<=innerWidth+1; }"), "Mobile save button is outside viewport"
        with measurement_tab.expect_navigation(wait_until="domcontentloaded"):
            button.click()
        expect(measurement_tab.locator("[data-job-card]")).to_contain_text("102.25")
        correction.locator("..").locator("summary").click()
        expect(correction.locator('input[name="value"]')).to_have_value("102.25")
        with measurement_tab.expect_navigation(wait_until="domcontentloaded"):
            measurement_tab.locator('button.language-button[value="ar-KW"]').click()
        assert measurement_tab.goto(measurement_url).status == 200
        expect(measurement_tab.locator("html")).to_have_attribute("dir", "rtl")
        correction.locator("..").locator("summary").click()
        expect(correction.get_by_role("button", name="حفظ القياس")).to_be_visible()
        expect(correction.locator('input[name="value"]')).to_have_value("102.25")
        correction.locator('input[name="value"]').fill("103")
        correction.locator('input[name="reason"]').fill("CI Arabic mobile correction")
        with measurement_tab.expect_navigation(wait_until="domcontentloaded"):
            correction.get_by_role("button", name="حفظ القياس").click()
        expect(measurement_tab.locator("[data-job-card]")).to_contain_text("103")
        # Owner may view the same corrected order but must never see edit controls.
        owner_measurement_tab = owner_ctx.new_page()
        try:
            assert owner_measurement_tab.goto(measurement_url).status == 200
            expect(owner_measurement_tab.locator("form[data-measurement-correction]")).to_have_count(0)
        finally:
            owner_measurement_tab.close()
    finally:
        measurement_ctx.close()
    print("PASS: assigned Tailor mobile measurement save, persisted values, Arabic RTL and Owner read-only")

    # Test the four requested management actions before the separate website import regression.
    # The service suite creates the latest order exclusively for these browser operations.
    from decimal import Decimal
    def management_language(culture, path):
        # The existing language action returns to the role workspace.
        with page.expect_navigation(wait_until="domcontentloaded"):
            page.locator(f'button.language-button[value="{culture}"]').click()
        goto(path)
        expect(page.locator("html")).to_have_attribute("dir","rtl" if culture=="ar-KW" else "ltr")
    fixture_invoice=os.environ.get("CI_BROWSER_MANAGEMENT_INVOICE")
    goto("/orders?search="+fixture_invoice if fixture_invoice else "/orders")
    management_row=page.locator(f'tr[data-register-invoice="{fixture_invoice}"]') if fixture_invoice else page.locator("tr[data-register-invoice]").first
    management_invoice=management_row.get_attribute("data-register-invoice")
    assert management_invoice
    expect(management_row.locator("[data-cancel-open]")).to_have_count(0)
    management_row.get_by_role("link",name="Tailor jobs",exact=True).click()
    job_row=page.locator(f'tr[data-job-invoice="{management_invoice}"]')
    expect(job_row).to_have_count(1)
    job_row.get_by_role("link",name="Job card",exact=True).click()
    job_path=page.url.removeprefix(BASE)
    assert job_path.startswith("/production/card?")
    change=page.locator("[data-tailor-reassign]")
    expect(change).to_be_visible()
    assert change.locator('select[name="target"] option').count() >= 2
    management_language("ar-KW", job_path)
    expect(page.get_by_role("heading",name="تغيير الخياط",exact=True)).to_be_visible()
    management_language("en-US", job_path)
    change=page.locator("[data-tailor-reassign]")
    change.locator('select[name="target"]').select_option(index=1)
    change.locator('input[name="reason"]').fill("CI browser reassignment")
    change.locator('input[name="confirmed"]').check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        change.get_by_role("button",name="Confirm change").click()
    expect(page.locator("[data-job-card]")).to_contain_text("Tailor:")
    print("PASS: real Owner tailor reassignment form and bilingual UI")

    goto("/payments?invoice="+management_invoice)
    history=page.locator("[data-payment-history]")
    expect(history.locator("tbody tr")).to_have_count(2)
    refund=history.locator('[data-refund-open][data-method="2"]:not([data-reverse])')
    refund_value=refund.get_attribute("data-amount")
    assert Decimal(refund_value)>0
    refund.click()
    expect(page.locator("#refund-dialog")).to_be_visible()
    expect(page.locator("#refund-form input[name=amount]")).to_have_value(refund_value)
    expect(page.locator("#refund-reference")).to_be_visible()
    page.locator("#refund-back").click()
    expect(page.locator("#refund-dialog")).not_to_be_visible()
    management_language("ar-KW", "/payments?invoice="+management_invoice)
    page.locator('[data-refund-open][data-method="2"]:not([data-reverse])').click()
    expect(page.locator("#refund-title")).to_have_text("استرداد الدفعة")
    page.locator("#refund-back").click()
    management_language("en-US", "/payments?invoice="+management_invoice)
    page.locator('[data-refund-open][data-method="2"]:not([data-reverse])').click()
    form=page.locator("#refund-form")
    form.locator('textarea[name="reason"]').fill("CI browser recorded refund")
    form.locator('input[name="reference"]').fill("CI-BROWSER-REFUND")
    form.locator('input[name="confirmed"]').check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator("#refund-submit").click()
    expect(history.locator("tbody tr")).to_have_count(3)
    expect(history.locator(f'tr[data-payment-entry="-{refund_value}"]')).to_contain_text("Refund")
    expect(history.locator('[data-refund-open][data-method="2"]')).to_have_count(0)
    print("PASS: real Owner refund form, bilingual popup and saved negative refund entry")

    reverse=history.locator('[data-reverse="true"][data-method="4"]')
    reverse_value=reverse.get_attribute("data-amount")
    reverse.click()
    expect(page.locator("#refund-title")).to_have_text("Reverse payment")
    expect(page.locator("#refund-form input[name=amount]")).to_have_attribute("readonly","")
    expect(page.locator("#refund-reference")).not_to_be_visible()
    page.locator("#refund-back").click()
    management_language("ar-KW", "/payments?invoice="+management_invoice)
    page.locator('[data-reverse="true"][data-method="4"]').click()
    expect(page.locator("#refund-title")).to_have_text("عكس الدفعة")
    page.locator("#refund-back").click()
    management_language("en-US", "/payments?invoice="+management_invoice)
    page.locator('[data-reverse="true"][data-method="4"]').click()
    form=page.locator("#refund-form")
    form.locator('textarea[name="reason"]').fill("CI browser incorrect payment")
    form.locator('input[name="confirmed"]').check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator("#refund-submit").click()
    expect(history.locator("tbody tr")).to_have_count(4)
    expect(history.locator("tbody tr").last).to_have_attribute("data-payment-entry","-"+reverse_value)
    expect(history.locator("tbody tr").last).to_contain_text("Reversal")
    expect(history.locator("[data-refund-open]")).to_have_count(0)
    print("PASS: real Owner reversal form, bilingual popup and distinct saved reversal")

    goto("/orders?search="+management_invoice)
    management_row=page.locator(f'tr[data-register-invoice="{management_invoice}"]')
    management_row.locator("[data-cancel-open]").click()
    expect(page.locator("#cancel-order-dialog")).to_be_visible()
    expect(page.locator("#cancel-invoice")).to_have_text(management_invoice)
    page.locator("#cancel-order-back").click()
    expect(page.locator("#cancel-order-dialog")).not_to_be_visible()
    management_language("ar-KW", "/orders?search="+management_invoice)
    page.locator("[data-cancel-open]").click()
    expect(page.locator("#cancel-order-title")).to_have_text("إلغاء الطلب")
    page.locator("#cancel-order-back").click()
    management_language("en-US", "/orders?search="+management_invoice)
    management_row.locator("[data-cancel-open]").click()
    page.locator('#cancel-order-form textarea[name="reason"]').fill("CI browser settled cancellation")
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator('#cancel-order-form button[type="submit"]').click()
    goto("/payments?invoice="+management_invoice)
    expect(page.locator("[data-order-status]")).to_have_attribute("data-order-status","7")
    expect(page.locator("[data-payment-history] tbody tr")).to_have_count(4)
    expect(page.locator("[data-refund-open]")).to_have_count(0)
    assert not errors, errors
    print("PASS: real Owner settled cancellation, bilingual dialog and preserved payment history")

    # A disposable text PDF with the website's coordinate layout. No client details in source control.
    pdf_page = browser.new_page()
    pdf_page.set_content("""<style>
    @page { size: 595pt 842pt; margin: 0; }
    body { margin:0; font:10pt Arial,sans-serif; }
    span { position:absolute; white-space:nowrap; }
    </style>
    <span style="left:50pt;top:40pt">IBD-2026-99999</span>
    <span style="left:150pt;top:90pt">BILL TO</span>
    <span style="left:150pt;top:115pt">CI KW</span>
    <span style="left:150pt;top:135pt">55501235</span>
    <span style="left:350pt;top:180pt">SHIPPING ADDRESS</span>
    <span style="left:50pt;top:205pt">Area: Test</span>
    <span style="left:50pt;top:220pt">Block: 10</span>
    <span style="left:50pt;top:235pt">Street: 8</span>
    <span style="left:50pt;top:250pt">House: 112</span>
    <span style="left:50pt;top:265pt">Apt: 8</span>
    <span style="left:50pt;top:280pt">Country: Kuwait</span>
    <span style="left:400pt;top:315pt">ITEMS</span>
    <span style="left:360pt;top:345pt">Browser Product</span>
    <span style="left:310pt;top:365pt">Blue:Color / Size: M</span>
    <span style="left:390pt;top:390pt">MEASUREMENTS</span>
    <span style="left:70pt;top:415pt">13.000 KD</span>
    <span style="left:163pt;top:415pt">13.000 KD</span>
    <span style="left:256pt;top:415pt">1</span>
    <span style="left:305pt;top:415pt">100</span>
    <span dir="rtl" style="left:330pt;top:415pt">الطول (سم):</span>
    <span style="left:70pt;top:470pt">13.000 KD</span>
    <span style="left:155pt;top:470pt">Subtotal</span>
    <span style="left:70pt;top:490pt">FREE</span>
    <span style="left:155pt;top:490pt">Shipping</span>
    <span style="left:70pt;top:510pt">13.000 KD</span>
    <span style="left:155pt;top:510pt">Total</span>
    """)
    website_pdf = pdf_page.pdf(prefer_css_page_size=True)
    pdf_page.close()
    import_tab = owner_ctx.new_page()
    import_tab.on("pageerror", lambda e: errors.append(str(e)))
    assert import_tab.goto(BASE + "/pos").status == 200
    import_tab.locator("#order-channel").select_option("3")
    with import_tab.expect_response(lambda r: "/pos/import-website-pdf" in r.url) as good_pdf:
        import_tab.locator("#website-pdf-file").set_input_files({"name":"website-fixture.pdf","mimeType":"application/pdf","buffer":website_pdf})
    assert good_pdf.value.status == 200, good_pdf.value.text()
    parsed = good_pdf.value.json()
    assert parsed["reference"] == "IBD-2026-99999"
    assert parsed["mobile"] == "55501235"
    assert parsed["items"][0]["measurements"][0]["value"] == "100"
    assert parsed["total"] == 13
    expect(import_tab.locator("#selected-customer-name")).to_have_text("CI KW")
    expect(import_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(import_tab.locator("#cart-lines")).to_contain_text("Browser Product")
    expect(import_tab.locator("#cart-subtotal")).to_have_text("13.000")
    expect(import_tab.locator("#web-reference input")).to_have_value("IBD-2026-99999")
    expect(import_tab.locator("#order-fulfillment")).to_have_value("2")
    expect(import_tab.locator("#pos-address-text")).to_contain_text("112")
    import_tab.locator("#cart-lines").get_by_role("button",name="Edit").click()
    expect(import_tab.locator("#item-fields input[id^=measurement-]")).to_have_value("100")
    expect(import_tab.locator("#line-size option:checked")).to_have_text("M")
    expect(import_tab.locator("#line-colour option:checked")).to_have_text("Blue")
    import_tab.locator("#cancel-item").click()
    import_tab.close()
    print("PASS: valid website PDF parsing, existing customer match and POS draft autofill; no order/payment saved")
    cashier_ctx, cashier_tab = role_session("ci-cashier")
    assert cashier_tab.goto(BASE + "/dashboard").status == 200
    actions=cashier_tab.locator("[data-daily-actions]")
    expect(actions).to_be_visible()
    for key,href in (("new-order","/pos"),("find-order","/orders"),("payment","/payments"),("cash-register","/cash-register"),("new-customer","/customers/create")):
        action=actions.locator(f'[data-daily-action="{key}"]')
        expect(action).to_be_visible()
        # Payment route is checked against its actual endpoint below.
        if key!="payment": expect(action).to_have_attribute("href",href)
    expect(actions.locator('[data-daily-action="payment"]')).to_have_attribute("href","/payments")
    overview=cashier_tab.locator("[data-dashboard-orders]")
    if overview.count(): assert actions.bounding_box()["y"]<overview.bounding_box()["y"]
    nav=cashier_tab.locator(".fresh-app-sidebar")
    expect(nav.locator('[data-nav-group="cashier-more"]')).not_to_have_attribute("open","")
    expect(nav.locator('[data-module="sales-catalogue"]')).not_to_be_visible()
    nav.locator('[data-nav-group="cashier-more"] summary').click()
    expect(nav.locator('[data-module="sales-catalogue"]')).to_be_visible()
    for module in ("products","measurement-master","staff","shop"):
        expect(nav.locator(f'[data-module="{module}"]')).to_have_count(0)
    actions.locator('[data-daily-action="new-order"]').click()
    expect(cashier_tab).to_have_url(BASE+"/pos")
    print("PASS: SIMPLE-01 Cashier daily actions first, direct routes and existing restricted navigation")
    assert cashier_tab.goto(BASE + "/pos").status == 200
    guided=cashier_tab.locator("#fresh-booking")
    expect(guided).to_have_attribute("data-next-step","source")
    expect(cashier_tab.locator("#pos-next-step")).to_contain_text("Choose where the order came from")
    for selector,kind,color in (("#find-product","search","rgb(29, 78, 216)"),("#new-pos-customer","add","rgb(29, 78, 216)"),("#book-submit","save","rgb(22, 101, 52)")):
        control=cashier_tab.locator(selector)
        expect(control).to_have_attribute("data-ui-action",kind)
        assert control.evaluate("(el)=>getComputedStyle(el).backgroundColor")==color
        assert control.evaluate("(el)=>getComputedStyle(el,'::before').maskImage")!="none"
    expect(cashier_tab.locator("#book-submit")).to_be_disabled()
    expect(cashier_tab.locator("#pos-tailoring")).not_to_have_attribute("data-ui-action",re.compile(".+"))
    print("PASS: SIMPLE-07 shared action colors and icons, disabled confirmation and unchanged toggle semantics")
    expect(cashier_tab.locator("#order-channel")).to_have_value("")
    expect(cashier_tab.locator("#new-pos-customer")).to_be_disabled()
    cashier_tab.locator("#order-channel").select_option("1")
    expect(guided).to_have_attribute("data-next-step","customer")
    expect(cashier_tab.locator("#customer-search")).to_be_focused()
    expect(cashier_tab.locator("#import-website-pdf")).not_to_be_visible()
    def search_channel(channel):
        response=cashier_ctx.request.get(BASE+"/pos/booking-customers",params={"search":"CI ","channel":channel})
        assert response.status==200
        return response.json()
    for local_channel in (1,2):
        rows=search_channel(local_channel)
        assert any(r["countryCode"]=="KW" for r in rows)
        assert all(r["countryCode"]=="KW" for r in rows)
    assert any(r["countryCode"]=="SA" for r in search_channel(3))
    assert cashier_ctx.request.get(BASE+"/pos/booking-customers",params={"search":"CI ","channel":9}).status==400
    cashier_tab.locator("#customer-search").fill("+966501234567")
    expect(cashier_tab.locator("#customer-results")).to_contain_text("No matching customer")
    cashier_tab.locator("#order-channel").select_option("2")
    expect(cashier_tab.locator("#import-website-pdf")).not_to_be_visible()
    expect(cashier_tab.locator("#customer-results")).to_contain_text("No matching customer")
    cashier_tab.locator("#new-pos-customer").click()
    expect(cashier_tab.locator("#CountryCode")).to_have_value("KW")
    expect(cashier_tab.locator("#pos-customer-form [data-address-section]")).not_to_have_attribute("open", "")
    expect(cashier_tab.locator("#pos-customer-form #Area")).not_to_be_visible()
    expect(cashier_tab.locator("#pos-customer-form #Mobile")).to_be_focused()
    expect(cashier_tab.locator("#pos-customer-form #NameAr")).not_to_be_visible()
    cashier_tab.locator("#pos-customer-form [data-customer-optional] summary").click()
    expect(cashier_tab.locator("#pos-customer-form #AlternateMobile")).to_be_visible()
    cashier_tab.locator("#pos-customer-form [data-customer-optional] summary").click()
    assert cashier_tab.locator("#CountryCode option:enabled").evaluate_all("(options)=>options.map(o=>o.value)")==["KW"]
    token=cashier_tab.locator('#pos-customer-form input[name="__RequestVerificationToken"]').input_value()
    rejected=cashier_ctx.request.post(BASE+"/customers/create",form={"__RequestVerificationToken":token,"fromPos":"true","posChannel":2,"CountryCode":"SA","Name":"Invalid channel customer","Mobile":"+966501234568"})
    assert rejected.status==400
    cashier_tab.locator("#pos-customer-cancel").click()
    cashier_tab.locator("#order-channel").select_option("3")
    expect(cashier_tab.locator("#import-website-pdf")).to_be_visible()
    expect(cashier_tab.locator("#import-website-pdf")).to_be_enabled()
    with cashier_tab.expect_response(lambda r: "/pos/import-website-pdf" in r.url) as invalid_pdf:
        cashier_tab.locator("#website-pdf-file").set_input_files({"name":"invalid.pdf","mimeType":"application/pdf","buffer":b"not a PDF"})
    assert invalid_pdf.value.status==400
    expect(cashier_tab.locator("#pdf-import-dialog")).to_be_visible()
    expect(cashier_tab.locator("#pdf-import-close")).to_be_visible()
    cashier_tab.locator("#pdf-import-close").click()
    expect(cashier_tab.locator("#pdf-import-dialog")).not_to_be_visible()
    expect(cashier_tab.locator("#import-website-pdf")).to_be_enabled()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(0)
    cashier_tab.locator("#customer-search").fill("")
    cashier_tab.locator("#customer-search").fill("+966501234567")
    cashier_tab.locator("#customer-results").get_by_role("option").filter(has_text="CI SA").click()
    expect(cashier_tab.locator("#order-channel")).to_have_value("3")
    expect(cashier_tab.locator("#order-fulfillment")).to_have_value("2")
    expect(cashier_tab.locator("#order-fulfillment")).to_be_disabled()
    expect(cashier_tab.locator("#web-reference input")).to_be_visible()
    cashier_tab.locator("#web-reference input").fill("CI-UNSAVED-WEB")
    cashier_tab.locator("#new-pos-customer").click()
    assert cashier_tab.locator("#CountryCode option:enabled").count()==6
    cashier_tab.locator("#CountryCode").select_option("SA")
    expect(cashier_tab.locator("#pos-customer-form #House")).to_be_visible()
    expect(cashier_tab.locator("#pos-customer-form #House")).to_have_attribute("required", "")
    expect(cashier_tab.locator("#pos-customer-form [data-address-heading]")).to_have_attribute("aria-disabled", "true")
    expect(cashier_tab.locator("#pos-customer-form #House")).to_be_visible()
    cashier_tab.locator("#pos-customer-cancel").click()
    cashier_tab.locator("#order-channel").select_option("1")
    expect(cashier_tab.locator("#import-website-pdf")).not_to_be_visible()
    expect(cashier_tab.locator("#selected-customer-name")).to_have_text("No customer selected")
    cashier_tab.locator("#customer-search").fill("+96555501235")
    expect(cashier_tab.locator("#customer-results").get_by_role("option").filter(has_text="CI KW")).to_be_visible()
    cashier_tab.locator("#customer-search").press("Enter")
    expect(cashier_tab.locator("#selected-customer-name")).to_have_text("CI KW")
    expect(guided).to_have_attribute("data-next-step","product")
    expect(cashier_tab.locator("#order-channel")).to_be_enabled()
    expect(cashier_tab.locator("#order-channel")).to_have_value("1")
    expect(cashier_tab.locator("#order-fulfillment")).to_be_enabled()
    expect(cashier_tab.locator("#order-fulfillment")).to_have_value("1")
    expect(cashier_tab.locator("#web-reference input")).to_have_value("")
    expect(cashier_tab.locator("#web-reference input")).not_to_be_visible()
    print("PASS: channel filters customer search and registration; incompatible empty-cart customer cleared safely")
    cashier_tab.locator("#order-fulfillment").select_option("2")
    expect(cashier_tab.locator("#pos-address-summary")).to_be_visible()
    expect(cashier_tab.locator("#pos-address-text")).to_have_text("Test area · Block 1 · Street Test street · House 1234")
    expect(cashier_tab.locator("#order-details-panel")).not_to_be_visible()
    cashier_tab.locator("#edit-order-address").click()
    expect(cashier_tab.locator("#delivery-address")).to_be_visible()
    for field,value in (("area","Test area"),("block","1"),("street","Test street"),("house","1234")):
        expect(cashier_tab.locator('#delivery-address input[name="'+field+'"]')).to_have_value(value)
    expect(cashier_tab.locator("#saved-address-hint")).to_be_visible()
    cashier_tab.locator('#delivery-address input[name="house"]').fill("")
    cashier_tab.locator("#use-order-address").click()
    expect(cashier_tab.locator("#order-details-panel")).to_be_visible()
    expect(cashier_tab.locator("#pos-address-text")).to_contain_text("incomplete")
    cashier_tab.locator('#delivery-address input[name="house"]').fill("5678")
    cashier_tab.locator("#use-order-address").click()
    expect(cashier_tab.locator("#order-details-panel")).not_to_be_visible()
    expect(cashier_tab.locator("#pos-address-text")).to_contain_text("House 5678")
    assert cashier_ctx.request.get(BASE+"/pos/booking-customers",params={"search":"+96555501235","channel":1}).json()[0]["kuwaitAddress"]["house"]=="1234"
    partial=cashier_ctx.request.get(BASE+"/pos/booking-customers",params={"search":"5550123","channel":1})
    assert partial.status==200 and any(r["mobile"]=="+96555501235" for r in partial.json())
    assert all(r["countryCode"]=="KW" for r in partial.json())
    print("PASS: shared customer form, optional details, required GCC address and scoped partial mobile search")
    cashier_tab.locator("#order-fulfillment").select_option("1")
    expect(cashier_tab.locator("#pos-address-summary")).not_to_be_visible()
    expect(cashier_tab.locator("#delivery-address")).not_to_be_visible()
    cashier_tab.locator("#open-order-details").click()
    expect(cashier_tab.locator("#order-details-panel")).to_be_visible()
    expect(cashier_tab.locator("dialog[open]")).to_have_count(0)
    cashier_tab.locator("#open-order-details").click()
    expect(cashier_tab.locator("#order-details-panel")).not_to_be_visible()
    print("PASS: compact saved Kuwait address, in-place order-only edits and pickup hides address")
    cashier_tab.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE").click()
    expect(guided).to_have_attribute("data-next-step","measurements")
    expect(cashier_tab.locator("#line-size")).not_to_be_visible()
    expect(cashier_tab.locator("#line-colour")).not_to_be_visible()
    expect(cashier_tab.locator("#add-line")).to_be_enabled()
    expect(cashier_tab.locator("#item-schedule")).to_contain_text("Estimated delivery:",timeout=15000)
    expect(cashier_tab.locator("#item-schedule")).to_contain_text("Suggested tailor:")
    cashier_tab.locator("#add-line").click()
    expect(cashier_tab.locator("#cart-lines [data-line-delivery]")).to_contain_text(re.compile(r"\d{2}-\d{2}-\d{4}"),timeout=15000)
    expect(cashier_tab.locator("#cart-estimate-label")).to_contain_text("estimate")
    expect(guided).to_have_attribute("data-next-step","review")
    print("PASS: product delivery estimate before cart and item-wise schedule visible before payment")
    # Explicit draft save, then recover in another tab of the same account.
    draft_key=cashier_tab.locator('#book-form input[name="requestKey"]').input_value()
    # Auto-save must finish without clicking Save.
    expect(cashier_tab.locator("#pos-draft-status")).to_contain_text("Draft saved",timeout=15000)
    draft_response=cashier_ctx.request.get(BASE+"/pos/draft")
    assert draft_response.status==200 and draft_response.json()["draft"]["data"]["requestKey"]==draft_key
    assert "paymentMethod" not in draft_response.json()["draft"]["data"]
    draft_revision=draft_response.json()["draft"]["revision"]
    cashier_tab.locator("#save-pos-draft").click()
    assert cashier_ctx.request.get(BASE+"/pos/draft").json()["draft"]["revision"]==draft_revision
    cashier_tab.locator("#open-order-details").click()
    cashier_tab.locator('#book-form textarea[name="notes"]').fill("CI auto-saved note")
    expect(cashier_tab.locator("#pos-draft-status")).to_contain_text("Draft saved",timeout=15000)
    updated_draft=cashier_ctx.request.get(BASE+"/pos/draft").json()["draft"]
    assert updated_draft["revision"]!=draft_revision and updated_draft["data"]["notes"]=="CI auto-saved note"
    cashier_tab.locator("#open-order-details").click()
    recovery_tab=cashier_ctx.new_page()
    assert recovery_tab.goto(BASE+"/pos").status==200
    recovery_tab.locator("#recover-pos-draft").click()
    expect(recovery_tab.locator("#pos-draft-found")).to_be_visible()
    recovery_tab.locator("#continue-pos-draft").click()
    expect(recovery_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(recovery_tab.locator("#pos-draft-status")).to_contain_text("Draft recovered")
    expect(recovery_tab.locator('#book-form input[name="requestKey"]')).to_have_value(draft_key)
    expect(recovery_tab.locator("#delivery-quote-dialog")).not_to_be_visible()
    expect(recovery_tab.locator('#book-form textarea[name="notes"]')).to_have_value("CI auto-saved note")
    recovery_tab.close()
    assert cashier_ctx.request.get(BASE+"/pos/draft").json()["draft"]["revision"]==updated_draft["revision"]
    print("PASS: SIMPLE-08C3C automatic draft save, changed notes, unchanged manual save deduplication and recovery without payment confirmation")

    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    cashier_tab.locator("#new-pos-customer").click()
    expect(cashier_tab.locator("#pos-customer-dialog")).not_to_be_visible()
    expect(cashier_tab.locator("#booking-result")).to_contain_text("Remove the cart items")
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(cashier_tab.locator("#cart-delivery-date")).to_have_text(re.compile(r"^\d{2}-\d{2}-\d{4}$"), timeout=15000)
    cashier_tab.locator("#preview-delivery").click()
    expect(cashier_tab.locator("#delivery-quote-dialog")).to_be_visible()
    expect(guided).to_have_attribute("data-next-step","payment")
    # The real status endpoint is permission-scoped; simulate a closed drawer
    # without changing the register used by subsequent persisted payment fixtures.
    register_status = cashier_ctx.request.get(BASE+"/pos/cash-register-status")
    assert register_status.ok and set(register_status.json()) == {"open","canOpen"}
    test_register = {"open": False}
    def checkout_register_status(route):
        route.fulfill(json={"open":test_register["open"],"canOpen":True})
    def checkout_register_open(route):
        fields = route.request.post_data or ""
        assert 'name="cash"' in fields and "12.345" in fields
        assert 'name="operation"' in fields and 'name="requestKey"' in fields
        test_register["open"] = True
        route.fulfill(json={"open":True})
    cashier_tab.route("**/pos/cash-register-status",checkout_register_status)
    cashier_tab.route("**/cash-register/change",checkout_register_open)
    cashier_tab.locator('#checkout-method-buttons button[data-method="1"]').click()
    expect(cashier_tab.locator("#checkout-register-dialog")).to_be_visible()
    expect(cashier_tab.locator("#book-submit")).to_be_disabled()
    cashier_tab.locator("#checkout-register-back").click()
    expect(cashier_tab.locator("#delivery-quote-dialog")).to_be_visible()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(cashier_tab.locator("#book-submit")).to_be_disabled()
    cashier_tab.locator("#checkout-register-retry").click()
    expect(cashier_tab.locator("#checkout-register-dialog")).to_be_visible()
    cashier_tab.locator("#checkout-opening-cash").fill("12.345")
    cashier_tab.locator("#checkout-register-ok").click()
    expect(cashier_tab.locator("#checkout-register-dialog")).not_to_be_visible()
    expect(cashier_tab.locator("#delivery-quote-dialog")).to_be_visible()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(cashier_tab.locator("#book-submit")).to_be_enabled()
    assert test_register["open"]
    cashier_tab.unroute("**/pos/cash-register-status",checkout_register_status)
    cashier_tab.unroute("**/cash-register/change",checkout_register_open)
    print("PASS: closed cash register popup, back/reopen, opening amount and retained cart")
    cashier_tab.locator('#checkout-method-buttons button[data-method="4"]').click()
    expect(cashier_tab.locator('#checkout-method-buttons button[data-method="4"]')).to_have_attribute("aria-pressed","true")
    expected_total = cashier_tab.locator("#cart-total").inner_text()
    expect(cashier_tab.locator("#checkout-amount")).to_have_value(expected_total)
    expect(cashier_tab.locator("#checkout-balance")).to_have_text("0.000 KWD")
    expect(cashier_tab.locator("#book-submit")).to_be_disabled()
    expect(cashier_tab.locator("#checkout-guidance")).to_have_text("Enter the confirmed payment reference.")
    cashier_tab.locator("#checkout-reference").fill("CI-BROWSER-WAMD")
    cashier_tab.locator("#checkout-split").check()
    expect(cashier_tab.locator("#checkout-guidance")).to_have_text("Select a different second payment method.")
    cashier_tab.locator("#second-method").select_option("2")
    expect(cashier_tab.locator("#checkout-guidance")).to_have_text("Enter the second confirmed payment reference.")
    cashier_tab.locator("#second-reference").fill("CI-BROWSER-SPLIT-KNET")
    expect(cashier_tab.locator("#checkout-guidance")).not_to_be_visible()
    expect(cashier_tab.locator("#checkout-balance")).to_have_text("0.000 KWD")
    expect(cashier_tab.locator("#book-submit")).to_be_enabled()
    check_dialog_actions(cashier_tab, "#delivery-quote-dialog", ["#close-delivery-quote", "#book-submit"])
    expect(cashier_tab.locator("#book-submit")).to_be_enabled()
    print("PASS: split-payment confirmation actions remain within desktop and mobile viewports")
    booking_key=cashier_tab.locator('#book-form input[name="requestKey"]').input_value()
    separate_collections=[]
    cashier_tab.on("request", lambda r: separate_collections.append(r.url) if "/payments/collect" in r.url else None)
    # Observe actual browser navigation; the separate Windows CI verifies RDLC rendering.
    with cashier_ctx.expect_event("request", predicate=lambda r: "/pos/receipt-pdf?" in r.url, timeout=30000) as pdf_request:
        with cashier_tab.expect_response(lambda r: "/pos/book" in r.url and "confirmedQuote" in (r.request.post_data or ""), timeout=30000) as booking_response:
            cashier_tab.locator("#book-submit").click()
    assert booking_response.value.status == 200
    booking_data = booking_response.value.json()
    assert booking_data["payment"]["outstanding"] == 0
    invoice = booking_data["invoiceNumber"]
    assert cashier_ctx.request.get(BASE+"/pos/draft").json()["draft"] is None
    assert invoice.startswith("IBD-S-")
    from urllib.parse import urlparse, parse_qs
    pdf_query = parse_qs(urlparse(pdf_request.value.url).query)
    assert pdf_query["paper"] == ["80mm"] and pdf_query["id"] == [str(booking_data["id"])]
    assert pdf_request.value.frame.page != cashier_tab, "Invoice must open in a separate tab"
    expect(cashier_tab.locator("#delivery-quote-dialog")).not_to_be_visible()
    expect(cashier_tab.locator("dialog[open]")).to_have_count(0)
    expect(cashier_tab.locator("dialog.atelier-feedback")).not_to_be_visible()
    expect(cashier_tab.locator("#booking-payment")).to_have_count(0)
    expect(cashier_tab).to_have_url(BASE + "/pos")
    expect(cashier_tab.locator("#order-channel")).to_have_value("")
    expect(cashier_tab.locator("#customer-search")).to_be_disabled()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(0)
    assert not separate_collections, separate_collections
    expect(guided).to_have_attribute("data-next-step","source")
    print("PASS: SIMPLE-02 same POS guided source, customer, product, measurements, payment and next order")
    print("PASS: real Cashier POS single confirmation, saved payment, no extra popup, separate invoice request and unchanged POS route")
    # Recreate only the opaque interrupted-request marker, not the financial payload.
    recovery=cashier_tab.locator("[data-transaction-recovery]")
    actor_id=recovery.get_attribute("data-actor")
    storage_key="ibdaa:pending:v2:"+actor_id
    assert cashier_tab.evaluate("(k)=>localStorage.getItem(k)",storage_key) is None
    cashier_tab.evaluate("([k,key])=>localStorage.setItem(k,JSON.stringify({kind:1,key}))",[storage_key,booking_key])
    cashier_tab.reload()
    expect(recovery).to_be_visible()
    recovery.locator("[data-recovery-check]").click()
    expect(recovery.locator("[data-recovery-message]")).to_contain_text(invoice)
    expect(recovery.locator("[data-recovery-open]")).to_be_visible()
    expect(recovery.locator("[data-recovery-dismiss]")).not_to_be_visible()
    with cashier_tab.expect_navigation(wait_until="domcontentloaded"):
        recovery.locator("[data-recovery-open]").click()
    expect(cashier_tab.locator("[data-selected-payment-invoice]")).to_have_text(invoice)
    assert cashier_tab.evaluate("(k)=>localStorage.getItem(k)",storage_key) is None
    print("PASS: SIMPLE-08 restored opaque request marker, authorized committed booking lookup and no second booking")
    # Block a new request if its recovery marker cannot be persisted.
    blocked=cashier_tab.evaluate("""async (k)=>{
      const original=Storage.prototype.setItem, key=crypto.randomUUID();
      Storage.prototype.setItem=function(name,value){
        if(this===localStorage&&name===k)throw new DOMException('Storage disabled','QuotaExceededError');
        return original.call(this,name,value);
      };
      try{return {booking:await window.atelierRecovery.begin(1,key),payment:await window.atelierRecovery.begin(2,key),stored:localStorage.getItem(k)};}
      finally{Storage.prototype.setItem=original;}
    }""",storage_key)
    assert blocked=={"booking":False,"payment":False,"stored":None},blocked
    expect(recovery).to_be_visible()
    expect(recovery.locator("[data-recovery-message]")).to_contain_text("Recovery storage is unavailable")
    # Once storage works, begin and complete must retain/clear the same marker.
    restored=cashier_tab.evaluate("""async (k)=>{
      const key=crypto.randomUUID(),allowed=await window.atelierRecovery.begin(1,key);
      const saved=JSON.parse(localStorage.getItem(k)||"null");
      await window.atelierRecovery.complete(1,key);
      return {allowed,matched:saved?.key===key,cleared:localStorage.getItem(k)===null};
    }""",storage_key)
    assert restored=={"allowed":True,"matched":True,"cleared":True},restored
    expect(recovery).not_to_be_visible()
    print("PASS: SIMPLE-08C storage failure blocks new booking/payment before submission")
    # Missing result cannot be dismissed locally. A rejected approval leaves the key intact.
    unresolved_key=cashier_tab.evaluate("""async ()=>{
      const key=crypto.randomUUID();
      if(!await window.atelierRecovery.begin(1,key))throw Error("Claim failed");
      window.atelierRecovery.unknown(1,key);return key;
    }""")
    recovery.locator("[data-recovery-check]").click()
    expect(recovery.locator("[data-recovery-dismiss]")).to_be_visible()
    recovery.locator("[data-recovery-dismiss]").click()
    approval=recovery.locator("[data-recovery-approval]")
    expect(approval).to_be_visible()
    assert cashier_tab.evaluate("(k)=>JSON.parse(localStorage.getItem(k)).key",storage_key)==unresolved_key
    approval.locator('[name="approverName"]').fill("ci-cashier")
    approval.locator('[name="password"]').fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    approval.locator('[name="reviewed"]').check()
    approval.locator('button[type="submit"]').click()
    expect(recovery.locator("[data-recovery-message]")).to_contain_text("Authorized owner or admin approval required")
    assert cashier_tab.evaluate("(k)=>JSON.parse(localStorage.getItem(k)).key",storage_key)==unresolved_key
    approval.locator('[name="approverName"]').fill("catalogue-owner")
    approval.locator('[name="password"]').fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    with cashier_tab.expect_navigation(wait_until="domcontentloaded"):
        approval.locator('button[type="submit"]').click()
    expect(recovery).not_to_be_visible()
    assert cashier_tab.evaluate("(k)=>localStorage.getItem(k)",storage_key) is None
    print("PASS: SIMPLE-08C4 missing result requires authorized approval and server seal before marker clears")
    # A different tab must see the same opaque key and refuse another transaction.
    first_key=cashier_tab.evaluate("""async ()=>{
      const key=crypto.randomUUID();
      if(!await window.atelierRecovery.begin(1,key))throw Error("First claim failed");
      return key;
    }""")
    other_tab=cashier_ctx.new_page()
    assert other_tab.goto(BASE + "/pos").status == 200
    other_recovery=other_tab.locator("[data-transaction-recovery]")
    expect(other_recovery).to_be_visible()
    assert other_tab.evaluate("async ()=>await window.atelierRecovery.begin(2,crypto.randomUUID())") is False
    assert other_tab.evaluate("(k)=>JSON.parse(localStorage.getItem(k))",storage_key)=={"kind":1,"key":first_key}
    # Closing/reopening a tab must not erase the shared marker.
    other_tab.close()
    reopened=cashier_ctx.new_page()
    assert reopened.goto(BASE + "/pos").status == 200
    expect(reopened.locator("[data-transaction-recovery]")).to_be_visible()
    assert reopened.evaluate("(k)=>JSON.parse(localStorage.getItem(k))",storage_key)=={"kind":1,"key":first_key}
    assert reopened.evaluate("async key=>await window.atelierRecovery.complete(1,key)",first_key) is True
    reopened.close()
    assert cashier_tab.evaluate("(k)=>localStorage.getItem(k)",storage_key) is None
    print("PASS: SIMPLE-08C2 shared opaque marker, second tab blocked and reopened tab recovery")
    assert cashier_tab.goto(BASE + "/orders?search=" + invoice).status == 200
    order_row = cashier_tab.locator(f'[data-register-invoice="{invoice}"]')
    expect(order_row.locator("[data-urgent-open]")).to_have_count(0)
    order_list_url = cashier_tab.url
    # A target=_blank link may start its first navigation before Playwright
    # exposes the frame. Observe the new Page separately from the PDF request.
    expect(order_row.locator("[data-order-invoice-print]")).to_have_attribute("target", "_blank")
    with cashier_ctx.expect_page(timeout=30000) as invoice_page:
        with cashier_ctx.expect_event("request", predicate=lambda r: "/pos/receipt-pdf?" in r.url, timeout=30000) as list_pdf:
            order_row.locator("[data-order-invoice-print]").click()
    list_query = parse_qs(urlparse(list_pdf.value.url).query)
    assert list_query["paper"] == ["80mm"] and list_query["id"] == [str(booking_data["id"])]
    assert invoice_page.value != cashier_tab, "Order list invoice must open in a separate tab"
    expect(cashier_tab).to_have_url(order_list_url)
    print("PASS: Order List invoice opens same RDLC in a new tab and cashier has no urgent approval action")
    assert page.goto(BASE + "/orders?search=" + invoice).status == 200
    owner_row = page.locator(f'[data-register-invoice="{invoice}"]')
    old_due = owner_row.locator("[data-order-due]").inner_text()
    owner_row.locator("[data-urgent-open]").click()
    expect(page.locator("#urgent-order-dialog")).to_be_visible()
    expect(page.locator("#urgent-current")).to_have_value(old_due)
    expect(page.locator("#urgent-order-dialog .kuwait-date-text")).to_be_visible()
    expect(page.locator("#urgent-order-dialog .kuwait-date-text")).to_be_focused()
    page.locator("#urgent-order-dialog .kuwait-date-text").fill("31-02-2027")
    assert not page.locator("#urgent-order-dialog .kuwait-date-text").evaluate("(el) => el.checkValidity()")
    page.locator("#urgent-order-dialog .kuwait-date-text").fill("")
    expect(page.locator("#urgent-current")).to_have_attribute("readonly", "")
    page.locator("#urgent-cancel").click()
    expect(page.locator("#urgent-order-dialog")).not_to_be_visible()
    expect(owner_row.locator("[data-order-due]")).to_have_text(old_due)
    expect(owner_row.locator("[data-urgent-open]")).to_be_focused()
    owner_row.locator("[data-urgent-open]").click()
    expect(page.locator("#urgent-order-dialog .kuwait-date-text")).to_have_value("")
    page.locator("#urgent-cancel").click()
    print("PASS: Owner urgent dialog opens from list; cancel leaves delivery unchanged and restores focus")

    tailor_ctx, tailor_tab = role_session("ci-tailor-edited")
    assert tailor_tab.goto(BASE + "/dashboard").status == 200
    expect(tailor_tab.locator("[data-dashboard-tailor]")).to_be_visible()
    expect(tailor_tab.locator("[data-daily-actions]")).to_have_count(0)
    expect(tailor_tab.locator("[data-my-jobs-link]")).to_be_visible()
    print("PASS: SIMPLE-01 Tailor work-first dashboard, no cashier actions")
    for key in ("new-jobs", "assigned", "qc", "tailor-received", "tailor-in-progress", "tailor-urgent", "tailor-overdue", "tailor-due-today", "tailor-rework"):
        expect(tailor_tab.locator(f'[data-kpi="{key}"]')).to_be_visible()
    expect(tailor_tab.locator("[data-dashboard-orders]")).to_have_count(0)
    expect(tailor_tab.locator('[data-kpi="collection"], [data-kpi="outstanding"]')).to_have_count(0)
    rework_before=int(tailor_tab.locator('[data-kpi="tailor-rework"]').inner_text())
    for priority in (1,2,3,4):
        expect(tailor_tab.locator(f'[data-dashboard-job-priority="{priority}"]')).to_have_attribute("href", f"/production?priority={priority}")
    tailor_tab.locator('[data-dashboard-job-priority="4"]').click()
    expect(tailor_tab).to_have_url(BASE + "/production?priority=4")
    assert tailor_tab.goto(BASE + "/dashboard").status == 200
    tailor_tab.locator("[data-my-jobs-link]").click()
    expect(tailor_tab).to_have_url(BASE + "/production")
    row = tailor_tab.locator("tr[data-job-invoice]").filter(has_text=invoice)
    expect(row).to_have_count(1)
    tailor_tab.locator("#job-search").fill("CI-NO-MATCHING-JOB-999")
    tailor_tab.locator("[data-job-search-form] button[type=submit]").click()
    expect(tailor_tab.locator("[data-no-jobs]")).to_be_visible()
    expect(row).to_have_count(0)
    tailor_tab.locator("[data-clear-jobs]").click()
    expect(row).to_be_visible()
    tailor_tab.locator("#job-search").fill(invoice)
    tailor_tab.locator("#job-stage").select_option("1")
    tailor_tab.locator("[data-job-search-form] button[type=submit]").click()
    expect(row).to_be_visible()
    expect(tailor_tab.locator("tr[data-job-invoice]")).to_have_count(1)
    tailor_tab.locator("[data-clear-jobs]").click()
    tailor_tab.locator('[data-job-quick-priority="4"]').click()
    expect(tailor_tab.locator("#job-priority")).to_have_value("4")
    tailor_tab.locator('[data-job-quick-priority="0"]').click()
    expect(tailor_tab.locator("#job-priority")).to_have_value("0")
    tailor_tab.set_viewport_size({"width":390,"height":844})
    expect(row).to_be_visible()
    job_link=row.get_by_role("link", name="Job card", exact=True)
    job_link.scroll_into_view_if_needed()
    assert job_link.evaluate("(el)=>{const b=el.getBoundingClientRect();return b.left>=-1&&b.right<=innerWidth+1&&b.height>=44;}")
    job_link.click()
    expect(tailor_tab.locator("[data-job-next-step]")).to_be_visible()
    expect(tailor_tab.locator("[data-job-measurements]")).to_be_visible()
    identity=tailor_tab.locator("[data-job-identity]")
    expect(identity.locator("[data-job-number]")).to_contain_text(re.compile(r"#\d+"))
    expect(identity.locator("[data-job-due]")).to_be_visible()
    expect(identity.locator("[data-job-photo-image]")).to_be_visible()
    action=tailor_tab.locator("[data-job-primary-action]")
    expect(action).to_have_count(1)
    expect(action).to_be_visible()
    action.scroll_into_view_if_needed()
    assert action.evaluate("(el)=>{const b=el.getBoundingClientRect();return b.left>=-1&&b.right<=innerWidth+1&&b.height>=54;}")
    assert identity.evaluate("(el)=>!!(el.compareDocumentPosition(document.querySelector('[data-job-measurements]'))&Node.DOCUMENT_POSITION_FOLLOWING)")
    assert tailor_tab.locator("[data-job-next-step]").evaluate("(el)=>!!(el.compareDocumentPosition(document.querySelector('[data-job-measurements]'))&Node.DOCUMENT_POSITION_FOLLOWING)")
    tailor_tab.set_viewport_size({"width":1440,"height":1000})
    print("PASS: mobile tailor job list, direct priority filters and prominent next step")
    job_url = tailor_tab.url
    reference_photo=tailor_tab.locator("[data-job-photo-image]")
    expect(reference_photo).to_be_visible()
    tailor_tab.wait_for_function("img => img.complete && img.naturalWidth > 0",arg=reference_photo.element_handle())
    photo_url=reference_photo.get_attribute("src")
    assert photo_url and "/production/photo" in photo_url
    photo_result=tailor_ctx.request.get(BASE+photo_url)
    assert photo_result.status==200 and photo_result.headers["content-type"].startswith("image/")
    assert tailor_ctx.request.get(BASE+"/production/photo?id=9223372036854775807").status==404
    expect(tailor_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", "1")
    print("PASS: assigned tailor reads actual reference photo without POS permissions")
    # Use the existing second tailor fixture, not a new permission or image system.
    other_ctx, other_tab = role_session("ci-capacity-tailor")
    try:
        assert other_tab.goto(BASE + "/production").status == 200
        own_job=other_tab.locator("tr[data-job-invoice]").filter(has_text="CI-CAPACITY").first
        expect(own_job).to_be_visible()
        expect(other_tab.locator(f'tr[data-job-invoice="{invoice}"]')).to_have_count(0)
        assert other_ctx.request.get(job_url).status==404
        assert other_ctx.request.get(BASE+photo_url).status==404
        other_tab.locator("#job-search").fill(invoice)
        other_tab.locator("[data-job-search-form] button[type=submit]").click()
        expect(other_tab.locator("[data-no-jobs]")).to_be_visible()
        assert other_ctx.request.get(BASE+photo_url).status==404
    finally:
        other_ctx.close()
    print("PASS: second authenticated tailor cannot search, open or fetch photo of another tailor's job")
    for stage in (2, 3, 4):
        expect(tailor_tab.locator("[data-job-primary-action]")).to_have_count(1)
        tailor_tab.locator("form[data-production-update] button").click()
        expect(tailor_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", str(stage))
        expect(tailor_tab.locator("dialog[open]")).to_have_count(0)
    expect(tailor_tab.locator("[data-job-primary-action]")).to_have_count(0)
    expect(tailor_tab.locator("form[data-qc]")).to_have_count(0)
    print("PASS: SIMPLE-04 mobile identity, photo, due date, large next action and QC permission boundary")
    # Assigned tailor takes, returns and records waste as separate stock events.
    tailor_tab.get_by_role("link",name="Material usage",exact=True).click()
    usage_url=tailor_tab.url
    tailor_tab.set_viewport_size({"width":390,"height":844})
    expect(tailor_tab.locator('[data-usage-action="1"]')).to_have_attribute("aria-pressed","true")
    assert tailor_tab.locator('[data-usage-action="1"]').evaluate("(el)=>{const b=el.getBoundingClientRect();return b.height>=44&&b.left>=-1&&b.right<=innerWidth+1;}")
    expect(tailor_tab.locator("#usage-movement")).not_to_be_visible()
    source=tailor_tab.locator("#usage-source")
    source.select_option(source.locator("option").filter(has_text="CI fabric piece revised").first.get_attribute("value"))
    expect(tailor_tab.locator("[data-usage-unit]")).to_have_text("MTR")
    expect(tailor_tab.locator("#usage-available")).to_contain_text("Available in this stock piece:")
    expect(tailor_tab.locator("#usage-quantity")).to_have_attribute("max",source.locator("option:checked").get_attribute("data-available"))
    tailor_tab.locator("#usage-quantity").fill("2")
    tailor_tab.locator("#usage-notes").fill("CI browser take")
    tailor_tab.get_by_role("button",name="Save material entry",exact=True).click()
    issued=tailor_tab.locator("[data-material-usage-row]").filter(has_text="CI browser take")
    expect(issued.locator("td").nth(2)).to_have_text("2 MTR")
    issue_id=issued.get_attribute("data-material-usage-row")
    tailor_tab.locator('[data-usage-action="2"]').click()
    expect(tailor_tab.locator('[data-usage-action="2"]')).to_have_attribute("aria-pressed","true")
    expect(tailor_tab.locator("#usage-source")).not_to_be_visible()
    expect(tailor_tab.locator("#usage-quantity")).to_have_value("")
    tailor_tab.locator("#usage-issue").select_option(issue_id)
    tailor_tab.locator("#usage-quantity").fill("0.5")
    tailor_tab.locator("#usage-notes").fill("CI browser return")
    tailor_tab.get_by_role("button",name="Save material entry",exact=True).click()
    expect(tailor_tab.locator("[data-material-usage-row]").filter(has_text="CI browser return").locator("td").nth(3)).to_have_text("0.5 MTR")
    tailor_tab.locator('[data-usage-action="3"]').click()
    expect(tailor_tab.locator("[data-usage-guidance]")).to_contain_text("Stock is not deducted again.")
    tailor_tab.locator("#usage-issue").select_option(issue_id)
    tailor_tab.locator("#usage-quantity").fill("0.25")
    expect(tailor_tab.locator("#usage-notes")).to_have_attribute("required","")
    expect(tailor_tab.locator("[data-usage-notes-label]")).to_have_text("Waste reason (required)")
    tailor_tab.locator("#usage-notes").fill("CI browser cutting waste")
    tailor_tab.get_by_role("button",name="Save material entry",exact=True).click()
    expect(tailor_tab.locator("[data-material-usage-row]").filter(has_text="CI browser cutting waste").locator("td").nth(4)).to_have_text("0.25 MTR")
    expect(tailor_tab.locator("[data-material-cost]")).to_have_count(0)
    assert cashier_ctx.request.get(usage_url,max_redirects=0).status==403
    assert page.goto(usage_url).status==200
    expect(page.locator("[data-material-cost]").first).to_be_visible()
    assert tailor_tab.goto(job_url).status==200
    quantity_section=tailor_tab.locator("[data-job-material-quantities]")
    expect(quantity_section).to_contain_text("1.25 MTR")
    expect(quantity_section).to_contain_text("0.25 MTR")
    tailor_tab.set_viewport_size({"width":1440,"height":1000})
    print("PASS: SIMPLE-05 mobile material actions, unit and limit, original issue, required waste reason and existing stock ledger")
    print("PASS: assigned tailor takes and returns material, records waste and cannot view costs")
    expect(tailor_tab.locator("form[data-qc]")).to_have_count(0)
    expect(tailor_tab.locator("[data-labour-cost]")).to_have_count(0)
    expect(tailor_tab.locator("[data-job-material-cost]")).to_have_count(0)
    expect(tailor_tab.locator("[data-job-direct-balance]")).to_have_count(0)
    assert tailor_ctx.request.get(BASE + "/pos", max_redirects=0).status == 403
    assert tailor_ctx.request.get(BASE + "/pos/booking-alterations", max_redirects=0).status == 403
    assert tailor_ctx.request.get(BASE + "/customers", max_redirects=0).status == 403
    assert cashier_tab.goto(job_url).status == 200
    cashier_tab.locator("form[data-qc] button[value=false]").click()
    expect(cashier_tab.locator("#qc-guidance")).to_have_text("Enter the alteration reason before returning the job to the tailor.")
    expect(cashier_tab.locator("#qc-reason")).to_be_focused()
    expect(cashier_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", "4")
    cashier_tab.locator('button.language-button[value="ar-KW"]').click()
    expect(cashier_tab.locator("html")).to_have_attribute("dir", "rtl")
    assert cashier_tab.goto(job_url).status == 200
    cashier_tab.locator("form[data-qc] button[value=false]").click()
    expect(cashier_tab.locator("#qc-guidance")).to_have_text("أدخل سبب التعديل قبل إعادة العمل للخياط.")
    expect(cashier_tab.locator("#qc-reason")).to_be_focused()
    expect(cashier_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", "4")
    cashier_tab.locator('button.language-button[value="en-US"]').click()
    expect(cashier_tab.locator("html")).to_have_attribute("dir", "ltr")
    assert cashier_tab.goto(job_url).status == 200
    print("PASS: Arabic QC reason validation, RTL and English language restoration")
    cashier_tab.locator("#qc-reason").fill("CI browser sleeve correction")
    cashier_tab.locator("form[data-qc] button[value=false]").click()
    expect(cashier_tab.locator("#qc-guidance")).to_have_text("Enter rework minutes between 1 and 1440.")
    expect(cashier_tab.locator("#qc-rework-minutes")).to_be_focused()
    cashier_tab.locator("#qc-rework-minutes").fill("15")
    cashier_tab.locator("form[data-qc] button[value=false]").click()
    expect(cashier_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", "3")
    assert tailor_tab.goto(BASE + "/dashboard").status == 200
    expect(tailor_tab.locator('[data-kpi="tailor-rework"]')).to_have_text(str(rework_before+1))
    tailor_tab.locator('button.language-button[value="ar-KW"]').click()
    expect(tailor_tab.locator("html")).to_have_attribute("dir", "rtl")
    assert tailor_tab.goto(BASE + "/dashboard").status == 200
    expect(tailor_tab.locator("[data-dashboard-tailor]")).to_contain_text("تعديل مطلوب")
    expect(tailor_tab.locator('[data-kpi="tailor-rework"]')).to_have_text(str(rework_before+1))
    tailor_tab.locator('button.language-button[value="en-US"]').click()
    assert tailor_tab.goto(BASE + "/production").status == 200
    expect(row.locator("[data-rework-job]")).to_have_text("Alteration required")
    row.get_by_role("link", name="Job card", exact=True).click()
    expect(tailor_tab.locator("[data-alteration-reason]")).to_have_text("CI browser sleeve correction")
    tailor_tab.locator('button.language-button[value="ar-KW"]').click()
    expect(tailor_tab.locator("html")).to_have_attribute("dir", "rtl")
    assert tailor_tab.goto(job_url).status == 200
    expect(tailor_tab.locator("[data-alteration-instructions]")).to_contain_text("تعليمات التعديل بعد فحص الجودة")
    expect(tailor_tab.locator("[data-alteration-reason]")).to_have_text("CI browser sleeve correction")
    tailor_tab.locator('button.language-button[value="en-US"]').click()
    assert tailor_tab.goto(job_url).status == 200
    tailor_tab.locator("form[data-production-update] button").click()
    expect(tailor_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", "4")
    expect(tailor_tab.locator("[data-alteration-reason]")).to_have_text("CI browser sleeve correction")
    assert cashier_tab.goto(job_url).status == 200
    cashier_tab.locator("form[data-qc] button[value=true]").click()
    expect(cashier_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", "5")
    assert tailor_tab.goto(job_url).status == 200
    expect(tailor_tab.locator("[data-alteration-instructions]")).to_have_count(0)
    expect(tailor_tab.locator("[data-job-guidance]")).to_have_text("Work completed — QC passed.")
    expect(tailor_tab.locator("[data-job-primary-action]")).to_have_count(0)
    assert tailor_tab.goto(BASE + "/production").status == 200
    expect(row).to_have_count(0)
    tailor_tab.locator("#job-scope").select_option("2")
    tailor_tab.locator("#job-search").fill(invoice)
    tailor_tab.locator("[data-job-search-form] button[type=submit]").click()
    expect(row).to_be_visible()
    assert tailor_tab.goto(BASE + "/dashboard").status == 200
    expect(tailor_tab.locator('[data-kpi="tailor-rework"]')).to_have_text(str(rework_before))
    print("PASS: tailor dashboard counters, RTL, assigned rework notification and clearance after QC")
    print("PASS: tailor sees QC rework in English and Arabic, resubmits and sees work completed after QC")
    expect(cashier_tab.locator("dialog[open]")).to_have_count(0)
    # SIMPLE-06: search uses the same scoped order register and opens only an explicit match.
    assert cashier_tab.goto(BASE+"/payments").status==200
    expect(cashier_tab.locator("[data-payment-search] button")).to_have_attribute("data-ui-action","search")
    assert cashier_tab.locator("[data-payment-search] button").evaluate("(el)=>el.getBoundingClientRect().height")>=44
    for term in ("55501235","CI KW",invoice):
        cashier_tab.locator("#payment-search").fill(term)
        cashier_tab.locator("[data-payment-search] button").click()
        match=cashier_tab.locator(f'[data-payment-search-invoice="{invoice}"]')
        expect(match).to_be_visible()
        expect(match.locator("[data-payment-search-balance]")).to_have_attribute("data-payment-search-balance","0.000")
        expect(match.locator("[data-payment-search-mobile]")).to_contain_text("55501235")
    expect(cashier_tab.locator("#fresh-payment")).to_have_count(0)
    match.locator("[data-payment-search-open]").click()
    expect(cashier_tab.locator("[data-selected-payment-invoice]")).to_have_text(invoice)
    assert cashier_tab.goto(BASE+"/payments?search=CI-NO-MATCH-987654321").status==200
    expect(cashier_tab.locator("[data-payment-search-empty]")).to_be_visible()
    assert tailor_ctx.request.get(BASE+"/payments?search=55501235",max_redirects=0).status==403
    assert cashier_tab.goto(BASE + "/payments?invoice=" + invoice).status == 200
    print("PASS: SIMPLE-06 mobile, name and invoice search, explicit selection, paid order and unauthorized denial")
    expect(cashier_tab.locator("[data-payment-history]")).to_contain_text("WAMD")
    expect(cashier_tab.locator("[data-payment-history]")).to_contain_text("KNET")
    expect(cashier_tab.locator("[data-payment-entry]")).to_have_count(2)
    handover = cashier_tab.locator("form[data-handover]")
    handover.locator("input[name=confirmed]").check()
    handover.locator("button").click()
    expect(cashier_tab.locator("[data-order-status]")).to_have_attribute("data-order-status", "6")
    # Operational reports: actual booked and delivered order; both route and export authorization.
    goto("/reports")
    expect(page.locator('[data-module="reports"]').first).to_be_visible()
    expect(page.locator(f'tr[data-followup-invoice="{invoice}"][data-followup-stage="8"]').first).to_be_visible()
    page.locator('form[data-report-filter] select[name="stage"]').select_option("8")
    page.locator('form[data-report-filter] button[type="submit"]').click()
    expect(page.locator(f'tr[data-followup-invoice="{invoice}"]').first).to_be_visible()
    assert page.locator('tr[data-followup-stage]:not([data-followup-stage="8"])').count()==0
    for restricted in (cashier_ctx,tailor_ctx):
        for url in ("/reports","/reports?export=pdf","/reports?export=xlsx"):
            assert restricted.request.get(BASE+url,max_redirects=0).status==403
    print("PASS: owner order follow-up, stage filter and unauthorized report/export access rejected")
    # Profitability route, real job filter and independent role restrictions.
    admin_ctx, admin_tab = role_session("ci-admin")
    goto("/reports/job-profitability?search="+invoice)
    expect(page.locator('[data-report="job-profitability"]')).to_be_visible()
    profit_rows=page.locator("tr[data-profitability-job]")
    expect(profit_rows).to_have_count(1)
    expect(profit_rows.first).to_contain_text(invoice)
    expect(profit_rows.first).to_contain_text("Pending")
    page.locator('select[name="costing"]').select_option("2")
    page.locator('form[method="get"] button[type="submit"]').click()
    expect(profit_rows).to_have_count(1)
    expect(profit_rows.first.locator("a")).to_have_attribute("href",re.compile(r"/production/card\?id=\d+"))
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        for url in ("/reports/job-profitability","/reports/job-profitability?export=pdf","/reports/job-profitability?export=xlsx"):
            assert restricted.request.get(BASE+url,max_redirects=0).status==403
    print("PASS: MAT-07 owner profitability browser, pending filter, job link and restricted exports")

    print("PASS: assigned Tailor browser stages, Cashier QC and physical handover recording")

    goto("/tailors?date=2099-01-03")
    expect(page.locator("[data-individual-capacity]")).to_be_visible()
    assert page.locator("[data-tailor-day]").count()>0
    page.locator('tr[data-tailor="CI-BR-USER"]').get_by_role("link",name="Manage",exact=True).click()
    expect(page.locator("[data-capacity-dashboard]")).to_have_count(0)
    expect(page.locator("form[data-tailor-calendar] input[name=date]")).to_have_value("2099-01-03")
    form=page.locator("form[data-tailor-calendar]")
    original_skills=form.locator('input[data-select-item="true"]:checked').evaluate_all("(items)=>items.map(x=>x.name+\"=\"+x.value)")
    form.locator('[data-select-all="tailoring"]').check()
    expect(form.locator('[data-select-group]:has([data-select-all="tailoring"]) input[data-select-item="true"]:not(:checked)')).to_have_count(0)
    form.locator('[data-select-all="tailoring"]').uncheck()
    for item in form.locator('[data-select-group]:has([data-select-all="tailoring"]) input[data-select-item="true"]').all():
        if item.get_attribute("name")+"="+item.get_attribute("value") in original_skills: item.check()
    original_leave=form.locator('textarea[name="leave"]').input_value()
    form.locator("#add-leave").click()
    expect(form.locator("#leave-status")).to_have_text("Select a leave date first.")
    expect(form.locator("#leave-picker")).to_be_focused()
    expect(form.locator('textarea[name="leave"]')).to_be_hidden()
    form.locator("#leave-picker").fill("2099-01-01")
    form.locator("#add-leave").click()
    form.locator("#leave-picker").fill("2099-01-01")
    form.locator("#add-leave").click()
    expect(form.locator("#leave-status")).to_have_text("This leave date is already listed.")
    expect(form.locator('[data-configured-date="2099-01-01"]')).to_have_count(1)
    form.locator("#leave-picker").fill("2099-01-02")
    form.locator("#add-leave").click()
    expect(form.locator("#leave-status")).to_contain_text("Save tailor configuration")
    expect(form.locator("#leave-picker-display")).to_have_value("")
    expect(form.locator('[data-configured-date="2099-01-02"]')).to_be_visible()
    for added_date in ["2099-01-01","2099-01-02"]:
        if added_date not in original_leave.splitlines():
            form.locator(f'[data-configured-date="{added_date}"] button').click()
    expect(form.locator('textarea[name="leave"]')).to_have_value(original_leave)
    form.locator('input[name="hours"]').fill("8")
    form.locator('input[name="extraMinutes"]').fill("15")
    skill=form.locator("[data-skill]").filter(has_text="Browser Category Edited")
    skill.locator('input[type=checkbox]').check()
    skill.locator('input[type=number]').fill("45")
    with page.expect_navigation(wait_until="domcontentloaded"):
        form.get_by_role("button",name="Save tailor configuration",exact=True).click()
    expect(page.locator("[data-capacity-dashboard]")).to_have_count(0)
    expect(page.locator("form[data-tailor-calendar] input[name=date]")).to_have_value("2099-01-03")
    expect(page.locator('input[name="hours"]')).to_have_value("8")
    expect(page.locator('input[name="extraMinutes"]')).to_have_value("15")
    expect(page.locator("[data-skill]").filter(has_text="Browser Category Edited").locator('input[type=checkbox]')).to_be_checked()
    expect(page.locator("dialog[open]")).to_have_count(0)
    print("PASS: tailor working hours and category skills saved together")
    assert cashier_ctx.request.get(BASE+"/settings",max_redirects=0).status==403
    goto("/settings?section=payments")
    methods=page.locator('form[data-setup="payment-methods"]')
    for checkbox in methods.locator('input[type=checkbox]').all(): checkbox.uncheck()
    with page.expect_navigation(wait_until="domcontentloaded"):
        methods.get_by_role("button",name="Save payment methods").click()
    expect(methods.locator('input[type=checkbox]:checked')).to_have_count(0)
    assert cashier_tab.goto(BASE+"/pos").status==200
    assert cashier_tab.locator("#checkout-method option").evaluate_all("(options)=>options.map(o=>o.value)")==["","0"]
    expect(cashier_tab.locator("#checkout-split")).to_have_count(0)
    assert cashier_tab.goto(BASE+"/payments?invoice="+invoice).status==200
    expect(cashier_tab.locator("[data-payment-history]")).to_contain_text("WAMD")
    assert cashier_tab.goto(BASE+"/cash-register").status==200
    methods.locator('#payment-method-4').check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        methods.get_by_role("button",name="Save payment methods").click()
    assert cashier_tab.goto(BASE+"/pos").status==200
    cashier_tab.locator("#order-channel").select_option("1")
    cashier_tab.locator("#customer-search").fill("+96555501235")
    expect(cashier_tab.locator("#customer-results").get_by_role("option").filter(has_text="CI KW")).to_be_visible()
    cashier_tab.locator("#customer-search").press("Enter")
    cashier_tab.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE").click()
    cashier_tab.locator("#add-line").click()
    cashier_tab.locator("#preview-delivery").click()
    expect(cashier_tab.locator("#checkout-method")).to_have_value("4")
    expect(cashier_tab.locator('#checkout-method-buttons button[data-method="4"]')).to_have_attribute("aria-pressed","true")
    expect(cashier_tab.locator("#checkout-amount")).to_have_value(cashier_tab.locator("#cart-total").inner_text())
    expect(cashier_tab.locator("#checkout-split")).to_have_count(0)
    expect(cashier_tab.locator("#book-submit")).to_be_disabled()
    cashier_tab.locator("#close-delivery-quote").click()
    cashier_tab.locator("#cart-lines tr").get_by_role("button",name="Remove").click()
    print("PASS: one enabled payment method auto-selected without confirming an external payment")
    for checkbox in methods.locator('input[type=checkbox]').all(): checkbox.check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        methods.get_by_role("button",name="Save payment methods").click()
    expect(methods.locator('input[type=checkbox]:checked')).to_have_count(6)
    print("PASS: all methods off leaves unpaid checkout, historical payments and cash register available")
    goto("/settings/delivery")
    assignment=page.locator('form[data-setup="tailor-assignment"]')
    expect(assignment.locator("#automatic-tailor-assignment")).to_be_checked()
    assignment.locator("#automatic-tailor-assignment").uncheck()
    with page.expect_navigation(wait_until="domcontentloaded"):
        assignment.get_by_role("button",name="Save tailor assignment").click()
    expect(assignment.locator("#automatic-tailor-assignment")).not_to_be_checked()
    goto("/pos")
    page.locator("#order-channel").select_option("1")
    page.locator("#customer-search").fill("+96555501235")
    page.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
    page.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    page.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE").click()
    expect(page.locator("#manual-tailor")).to_be_visible()
    expect(page.locator("#item-schedule")).to_contain_text("Select a qualified tailor",timeout=15000)
    expect(page.locator("#add-line")).to_be_disabled()
    choices=page.locator("#manual-tailor option").all_text_contents()
    assert len(choices)>=2 and "min free" in choices[1] and "Delivery:" in choices[1], choices
    page.locator("#manual-tailor").select_option(index=1)
    expect(page.locator("#item-schedule")).to_contain_text("Selected tailor:",timeout=15000)
    expect(page.locator("#add-line")).to_be_enabled()
    page.locator("#add-line").click()
    expect(page.locator("#cart-lines [data-line-delivery]")).to_contain_text(re.compile(r"\d{2}-\d{2}-\d{4}"))
    page.locator("#cart-lines tr").get_by_role("button",name="Remove").click()
    goto("/settings/delivery")
    assignment.locator("#automatic-tailor-assignment").check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        assignment.get_by_role("button",name="Save tailor assignment").click()
    expect(assignment.locator("#automatic-tailor-assignment")).to_be_checked()
    print("PASS: manual tailor setting and eligible choices before cart, automatic setting restored")
    # Exercise existing holiday controls without saving changes to the test calendar.
    goto("/settings/delivery")
    original_holidays=page.locator("#holidays").input_value()
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("Select a holiday date first.")
    expect(page.locator("#holiday-picker")).to_be_focused()
    expect(page.locator("#holidays")).to_be_hidden()
    page.locator("#holiday-picker").fill("2099-01-01")
    page.locator("#add-holiday").click()
    page.locator("#holiday-picker").fill("2099-01-01")
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("This holiday is already listed.")
    page.locator("#holiday-picker").fill("2099-01-02")
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("Date added. Save calendar to apply.")
    expect(page.locator("#holiday-picker-display")).to_have_value("")
    expect(page.locator('[data-configured-date="2099-01-02"]')).to_be_visible()
    for added_date in ["2099-01-01","2099-01-02"]:
        if added_date not in original_holidays.splitlines():
            page.locator(f'[data-configured-date="{added_date}"] button').click()
    expect(page.locator("#holidays")).to_have_value(original_holidays)
    page.locator('button.language-button[value="ar-KW"]').click()
    expect(page.locator("html")).to_have_attribute("lang", "ar")
    expect(page.locator("html")).to_have_attribute("dir", "rtl")
    goto("/settings/delivery")
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("اختر تاريخ العطلة أولاً.")
    goto("/pos")
    page.locator("#order-channel").select_option("1")
    page.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    page.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE").click()
    expect(page.locator("#item-dialog")).not_to_be_visible()
    expect(page.locator("#customer-search-status")).to_have_text("يرجى اختيار العميل أولاً.")
    expect(page.locator("#customer-search")).to_be_focused()
    page.locator('button.language-button[value="en-US"]').click()
    expect(page.locator("html")).to_have_attribute("lang", "en")
    expect(page.locator("html")).to_have_attribute("dir", "ltr")
    print("PASS: holiday guidance in English and Arabic, Arabic customer-first POS and RTL switch")
    # This fixture intentionally has its delegated privileges revoked by the SQL test.
    for restricted_path in ("/products", "/users", "/pos", "/customers"):
        assert admin_ctx.request.get(BASE + restricted_path, max_redirects=0).status == 403, restricted_path
    print("PASS: revoked Admin browser session cannot open restricted modules")

    goto("/suppliers")
    expect(page.locator('[data-module="suppliers"]:visible')).to_be_visible()
    page.get_by_role("link",name="New supplier").click()
    page.locator("#Name").fill("CI Browser Supplier")
    page.locator("#SupplierType").select_option("3")
    page.locator("#CountryCode").select_option("MA")
    expect(page.locator("#DefaultCurrency")).to_have_value("MAD")
    expect(page.locator("#Mobile")).to_have_attribute("placeholder","+212")
    page.locator("#Mobile").fill("+212612345679")
    page.get_by_role("button",name="Save supplier").click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/suppliers")+"\\?search=SUP-"))
    expect(page.locator("[data-supplier-register]")).to_be_visible()
    expect(page.locator("tr[data-supplier-id]")).to_contain_text("CI Browser Supplier")
    page.locator("tr[data-supplier-id]").get_by_role("link",name=re.compile("Edit")).click()
    page.locator("#Name").fill("CI Browser Supplier Edited")
    page.locator("#IsActive").uncheck()
    page.get_by_role("button",name="Save supplier").click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/suppliers")+"\\?search=SUP-"))
    expect(page.locator("tr[data-supplier-id]")).to_contain_text("Inactive")
    goto("/suppliers?search=CI%20Browser&active=false")
    expect(page.locator("tr[data-supplier-id]")).to_contain_text("CI Browser Supplier Edited")
    page.locator("tr[data-supplier-id]").get_by_role("link",name=re.compile("Edit")).click()
    page.locator("#IsActive").check()
    page.get_by_role("button",name="Save supplier").click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/suppliers")+"\\?search=SUP-"))
    expect(page.locator("tr[data-supplier-id] td").filter(has_text=re.compile(r"^Active$"))).to_be_visible()
    page.once("dialog",lambda dialog: dialog.accept())
    page.locator("tr[data-supplier-id]").get_by_role("button",name="Deactivate",exact=True).click()
    expect(page.locator("tr[data-supplier-id]").filter(has_text="CI Browser Supplier Edited").get_by_text("Inactive",exact=True)).to_be_visible()
    page.once("dialog",lambda dialog: dialog.accept())
    page.locator("tr[data-supplier-id]").filter(has_text="CI Browser Supplier Edited").get_by_role("button",name="Activate",exact=True).click()
    expect(page.locator("tr[data-supplier-id]").filter(has_text="CI Browser Supplier Edited").get_by_text("Active",exact=True)).to_be_visible()
    goto("/suppliers?country=MA&type=3&active=true")
    expect(page.locator("tr[data-supplier-id]").filter(has_text="CI Browser Supplier Edited")).to_be_visible()
    page.locator('button.language-button[value="ar-KW"]').click()
    goto("/suppliers")
    expect(page.locator("html")).to_have_attribute("dir","rtl")
    expect(page.get_by_role("heading",name="الموردون")).to_be_visible()
    page.locator('button.language-button[value="en-US"]').click()
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        assert restricted.request.get(BASE+"/suppliers",max_redirects=0).status==403
        assert restricted.request.get(BASE+"/suppliers/edit",max_redirects=0).status==403
    print("PASS: supplier browser create, edit, deactivate, reactivate, search, Arabic RTL and permission denial")

    goto("/units")
    expect(page.locator('[data-module="units"]:visible')).to_be_visible()
    expect(page.locator("tr[data-unit-id]").filter(has_text="MTR")).to_be_visible()
    page.get_by_role("link",name="New unit").click()
    page.locator("#Code").fill("CIBROW")
    page.locator("#Name").fill("CI Browser Unit")
    page.locator("#NameAr").fill("وحدة المتصفح")
    page.locator("#DecimalPlaces").select_option("3")
    page.get_by_role("button",name="Save unit").click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/units")+"\\?search=CIBROW"))
    expect(page.locator("tr[data-unit-id]")).to_contain_text("CI Browser Unit")
    page.locator("tr[data-unit-id]").get_by_role("link",name="Edit",exact=True).click()
    expect(page.locator("#Code")).not_to_be_editable()
    expect(page.locator("#DecimalPlaces")).not_to_be_editable()
    page.locator("#Name").fill("CI Browser Unit revised")
    page.locator("#IsActive").uncheck()
    page.get_by_role("button",name="Save unit").click()
    expect(page.locator("tr[data-unit-id]").get_by_text("Inactive",exact=True)).to_be_visible()
    goto("/units?search=CIBROW&active=false")
    page.locator("tr[data-unit-id]").get_by_role("link",name="Edit",exact=True).click()
    page.locator("#IsActive").check()
    page.get_by_role("button",name="Save unit").click()
    expect(page.locator("tr[data-unit-id]").get_by_text("Active",exact=True)).to_be_visible()
    page.locator('button.language-button[value="ar-KW"]').click()
    goto("/units")
    expect(page.locator("html")).to_have_attribute("dir","rtl")
    expect(page.get_by_role("heading",name="الوحدات")).to_be_visible()
    page.locator('button.language-button[value="en-US"]').click()
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        assert restricted.request.get(BASE+"/units",max_redirects=0).status==403
        assert restricted.request.get(BASE+"/units/edit",max_redirects=0).status==403
    print("PASS: unit browser create, edit, deactivate, reactivate, search, Arabic RTL and permission denial")

    goto("/material-categories")
    page.get_by_role("link",name="New material category").click()
    page.locator("#Code").fill("CIBMAT")
    page.locator("#Name").fill("CI Browser Material Category")
    page.get_by_role("button",name="Save category").click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/material-categories")+"\\?search=CIBMAT"))
    expect(page.locator("tr[data-material-category-id]")).to_contain_text("CI Browser Material Category")
    goto("/materials")
    page.get_by_role("link",name="New material").click()
    page.locator("#Name").fill("CI Browser Fabric")
    page.locator("#CategoryId").select_option(label="CI Browser Material Category")
    page.locator("#BaseUnitId").select_option(page.locator("#BaseUnitId option").filter(has_text=re.compile("^MTR")).get_attribute("value"))
    page.locator("#TrackingType").select_option("2")
    page.locator("#MinimumStock").fill("1.250")
    page.get_by_role("button",name="Save material").click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/materials")+"\\?search=MAT-"))
    expect(page.locator("tr[data-material-id]")).to_contain_text("CI Browser Fabric")
    page.locator("tr[data-material-id]").get_by_role("link",name="Edit",exact=True).click()
    page.locator("#Name").fill("CI Browser Fabric revised")
    page.locator("#IsActive").uncheck()
    page.get_by_role("button",name="Save material").click()
    expect(page.locator("tr[data-material-id]").get_by_text("Inactive",exact=True)).to_be_visible()
    page.locator("tr[data-material-id]").get_by_role("link",name="Edit",exact=True).click()
    page.locator("#IsActive").check()
    page.get_by_role("button",name="Save material").click()
    expect(page.locator("tr[data-material-id]").get_by_text("Active",exact=True)).to_be_visible()
    page.locator('button.language-button[value="ar-KW"]').click()
    goto("/materials")
    expect(page.locator("html")).to_have_attribute("dir","rtl")
    expect(page.get_by_role("heading",name="المواد")).to_be_visible()
    page.locator('button.language-button[value="en-US"]').click()
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        for path in ("/materials","/materials/edit","/material-categories","/material-categories/edit"):
            assert restricted.request.get(BASE+path,max_redirects=0).status==403
    print("PASS: material category and material browser CRUD, Arabic RTL and permissions")

    goto("/products/create")
    basic=section("Basic details")
    select_field(basic,"Category").select_option(label="Browser Category Edited")
    select_field(basic,"Product type").select_option("1")
    expect(basic.get_by_label("Production minutes",exact=True)).to_have_count(0)
    basic.locator('[data-editor-panel="optional"] > summary').click()
    basic.get_by_label("Product code",exact=True).fill("CI-BR-READY")
    basic.get_by_label("English name",exact=True).fill("Browser Ready Garment")
    basic.get_by_label("Arabic name",exact=True).fill("لباس جاهز تجريبي")
    basic.get_by_label("Price (KWD)",exact=True).fill("20")
    basic.get_by_label("Active",exact=True).check()
    save("/products")
    goto("/products?type=1&search=CI-BR-READY")
    expect(page.get_by_role("row").filter(has_text="CI-BR-READY")).to_contain_text("Ready-made")
    goto("/purchases/edit")
    editor=page.locator("[data-purchase-editor]")
    editor.get_by_label("Supplier",exact=True).select_option(label="CI Browser Supplier Edited")
    editor.get_by_label("Invoice currency",exact=True).select_option("KWD")
    editor.get_by_label("Supplier invoice / reference",exact=True).fill("CI-BROWSER-PURCHASE")
    item=editor.get_by_label("Material / ready-made item",exact=True)
    item.first.select_option(item.first.locator("option").filter(has_text="CI Browser Fabric revised").get_attribute("value"))
    editor.get_by_label("Quantity / length (MTR)",exact=True).fill("15")
    editor.get_by_label("Unit cost in invoice currency",exact=True).first.fill("2")
    editor.get_by_role("button",name="Add line",exact=True).click()
    item.last.select_option(item.last.locator("option").filter(has_text="Browser Ready Garment").get_attribute("value"))
    editor.get_by_label("Quantity / length (PCS)",exact=True).fill("2")
    editor.get_by_label("Unit cost in invoice currency",exact=True).last.fill("10")
    editor.get_by_label("Agent fee (KWD)",exact=True).fill("1")
    editor.get_by_label("Shipping (KWD)",exact=True).fill("2")
    editor.get_by_role("button",name="Save draft",exact=True).click()
    expect(page).to_have_url(re.compile(re.escape(BASE+"/purchases/edit")+"\\?id="))
    expect(editor.get_by_text("53.000",exact=True)).to_be_visible()
    editor.get_by_label("Shipping (KWD)",exact=True).fill("3")
    editor.get_by_role("button",name="Save draft",exact=True).click()
    expect(editor.get_by_text("54.000",exact=True)).to_be_visible()
    page.once("dialog",lambda dialog:dialog.accept())
    editor.get_by_role("button",name="Cancel draft",exact=True).click()
    expect(page).to_have_url(BASE+"/purchases")
    expect(page.get_by_role("row").filter(has_text="CI-BROWSER-PURCHASE")).to_contain_text("Cancelled")
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        assert restricted.request.get(BASE+"/purchases",max_redirects=0).status==403
        assert restricted.request.get(BASE+"/purchases/edit",max_redirects=0).status==403
    goto("/purchases/edit")
    editor=page.locator("[data-purchase-editor]")
    editor.get_by_label("Supplier",exact=True).select_option(label="CI Browser Supplier Edited")
    editor.get_by_label("Invoice currency",exact=True).select_option("KWD")
    editor.get_by_label("Supplier invoice / reference",exact=True).fill("CI-BROWSER-POST")
    item=editor.get_by_label("Material / ready-made item",exact=True)
    item.select_option(item.locator("option").filter(has_text="CI Browser Fabric revised").get_attribute("value"))
    editor.get_by_label("Quantity / length (MTR)",exact=True).fill("12")
    editor.get_by_label("Unit cost in invoice currency",exact=True).fill("2")
    editor.get_by_label("Shipping (KWD)",exact=True).fill("1")
    editor.get_by_role("button",name="Save draft",exact=True).click()
    expect(editor.get_by_text("25.000",exact=True)).to_be_visible()
    page.once("dialog",lambda dialog:dialog.accept())
    editor.get_by_role("button",name="Post saved draft",exact=True).click()
    expect(editor.get_by_role("link",name="View stock receipts",exact=True)).to_be_visible()
    expect(editor.get_by_role("button",name="Save draft",exact=True)).to_have_count(0)
    posted_url=page.url
    editor.get_by_role("link",name="Supplier payments",exact=True).click()
    expect(page.locator("[data-payment-due]")).to_have_text("24.000 KWD")
    page.locator("#supplier-amount").fill("4")
    page.locator("#supplier-reference").fill("CI browser transfer")
    page.get_by_role("button",name="Record payment",exact=True).click()
    expect(page.locator("[data-payment-due]")).to_have_text("20.000 KWD")
    expect(page.locator("[data-payment-paid]")).to_have_text("4.000 KWD")
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        assert restricted.request.get(page.url,max_redirects=0).status==403
    payment=page.locator("[data-supplier-payment-row]").filter(has_text="CI browser transfer")
    payment.get_by_role("textbox",name="Reversal reason").fill("CI browser correction")
    payment.get_by_role("button",name="Reverse entry",exact=True).click()
    expect(page.locator("[data-payment-due]")).to_have_text("24.000 KWD")
    print("PASS: supplier bank payment and reversal browser with owner-only access")
    assert page.goto(posted_url).status==200
    editor.get_by_role("link",name="View stock receipts",exact=True).click()
    expect(page.locator("tr[data-stock-receipt]")).to_contain_text("25.000")
    expect(page.locator("tr[data-stock-receipt]")).to_contain_text("12 MTR")
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        assert restricted.request.get(BASE+"/inventory",max_redirects=0).status==403
    print("PASS: ready-made browser master, mixed draft lifecycle, stock posting and permissions")

    # Existing backend fixture has two received ready-made pieces, released by cancellation.
    assert cashier_tab.goto(BASE+"/pos").status==200
    cashier_tab.locator("#order-channel").select_option("1")
    cashier_tab.locator("#customer-search").fill("+96555501235")
    cashier_tab.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
    cashier_tab.locator("#order-channel").select_option("1")
    cashier_tab.locator("#order-fulfillment").select_option("1")
    # MAT-02: standard materials loaded using the existing product-details request.
    cashier_tab.locator("#product-search").fill("CI-DJ")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-DJ").click()
    expect(cashier_tab.locator("#item-materials")).to_be_visible()
    mapped_row=cashier_tab.locator("[data-pos-material]").filter(has_text="CI fabric piece")
    expect(mapped_row).to_have_count(1)
    # The SQL acceptance deliberately changes the original 3.5 MTR BOM to 4
    # after booking, so new POS lines must use 4 while existing jobs retain 3.5.
    expect(mapped_row.locator("[data-material-per-piece]")).to_have_value("4.000")
    expect(mapped_row.locator("[data-material-total]")).to_have_text("4.000")
    cashier_tab.locator("#line-qty").fill("2")
    expect(mapped_row.locator("[data-material-total]")).to_have_text("8.000")
    mapped_row.locator("[data-material-per-piece]").fill("2.250")
    expect(mapped_row.locator("[data-material-total]")).to_have_text("4.500")
    cashier_tab.locator("#line-qty").fill("3")
    expect(mapped_row.locator("[data-material-total]")).to_have_text("6.750")
    mapped_row.locator("[data-material-per-piece]").fill("0")
    expect(mapped_row.locator("[data-material-total]")).to_have_text("0.000")
    cashier_tab.get_by_role("button",name="Reset to standard",exact=True).click()
    expect(mapped_row.locator("[data-material-per-piece]")).to_have_value("4.000")
    expect(mapped_row.locator("[data-material-total]")).to_have_text("12.000")
    print("PASS: MAT-03 editable per-garment quantity, multiplication, zero and reset")
    # Make the tailoring draft eligible for a real estimate before checking
    # material-only input events. An incomplete draft would give a false zero.
    size_control=cashier_tab.locator("#line-size")
    if not size_control.input_value():
        size_control.select_option(index=1)
        expect(cashier_tab.locator("#item-loading")).to_have_text("")
    colour_control=cashier_tab.locator("#line-colour")
    if not colour_control.input_value():
        colour_control.select_option(index=1)
    for control in cashier_tab.locator("#item-fields input[type=number][required][id^=measurement-]").all():
        control.fill("101")
    for control in cashier_tab.locator("#item-fields select[id^=method-]:not([disabled])").all():
        control.select_option("2")
    material_schedule=[]
    def track_material_schedule(request):
        if urlparse(request.url).path=="/pos/book" and request.method=="POST" and "scheduleOnly" in (request.post_data or ""):
            material_schedule.append(request.post_data or "")
    cashier_tab.on("request",track_material_schedule)
    with cashier_tab.expect_response(lambda r: urlparse(r.url).path=="/pos/book" and "scheduleOnly" in (r.request.post_data or "") and r.status==200,timeout=15000):
        cashier_tab.locator("#line-qty").fill("2")
    cashier_tab.wait_for_load_state("networkidle",timeout=15000)
    before_material=len(material_schedule)
    assert before_material>0 and all("quantityPerPiece" not in body for body in material_schedule)
    material_input=mapped_row.locator("[data-material-per-piece]")
    for value in ("2.250","0","3.000"):
        material_input.fill(value)
        expect(material_input).to_have_value(value)
        cashier_tab.wait_for_timeout(400)
    # The shared Kuwait numeric-input guard cancels negative beforeinput/paste
    # when min=0. A real fill must retain the previous valid quantity.
    material_input.fill("-1")
    expect(material_input).to_have_value("3.000")
    expect(cashier_tab.locator("#add-line")).to_be_enabled()
    cashier_tab.wait_for_timeout(400)
    # Exercise the independent draft guard as well, including a value injected
    # without beforeinput (e.g. programmatic assignment). Do not weaken SQL checks.
    for value in ("-1","1.2345",""):
        material_input.evaluate("(el, value) => { el.value = value; el.dispatchEvent(new Event('input', {bubbles:true})); }",value)
        expect(material_input).to_have_value(value)
        expect(mapped_row.locator("[data-material-total]")).to_have_text("—")
        expect(cashier_tab.locator("#add-line")).to_be_disabled()
        cashier_tab.wait_for_timeout(400)
    print("PASS: MAT-03P shared negative input guard and independent invalid draft validation")
    cashier_tab.get_by_role("button",name="Reset to standard",exact=True).click()
    expect(material_input).to_have_value("4.000")
    expect(cashier_tab.locator("#add-line")).to_be_enabled()
    cashier_tab.wait_for_timeout(400)
    assert len(material_schedule)==before_material,"Material-only edits triggered schedule requests"
    cashier_tab.remove_listener("request",track_material_schedule)
    print("PASS: MAT-03P material editing and reset make zero schedule requests; garment quantity still estimates")
    # MAT-04: preserve distinct quantities for the same product/material.
    material_input.fill("2.250")
    # Reuse this real, valid draft's garment choices in the later mixed-booking
    # acceptance instead of assuming catalogue IDs or measurement definitions.
    mat04_choices=cashier_tab.locator("#item-fields").evaluate("""root => ({
        sizeId:Number(root.querySelector('#line-size').value)||null,
        colourId:Number(root.querySelector('#line-colour').value)||null,
        measurements:Array.from(root.querySelectorAll('[id^="measurement-"]')).filter(el=>el.matches('input,select,textarea')&&el.value.trim()).map(el=>{
            const id=Number(el.id.slice('measurement-'.length));
            const method=root.querySelector('#method-'+id)?.value;
            return {id,value:el.value.trim(),...(method?{method:Number(method)}:{})};
        })
    })""")
    cashier_tab.locator("#add-line").click()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(cashier_tab.locator("[data-cart-material-quantity]")).to_have_text("4.500 MTR")
    cashier_tab.locator("#cart-lines tr").first.get_by_role("button",name="Edit",exact=True).click()
    expect(cashier_tab.locator("#item-loading")).to_have_text("")
    expect(material_input).to_have_value("2.25")
    cashier_tab.locator("#line-qty").fill("3")
    expect(cashier_tab.locator("#add-line")).to_be_enabled(timeout=15000)
    cashier_tab.locator("#add-line").click()
    expect(cashier_tab.locator("[data-cart-material-quantity]")).to_have_text("6.750 MTR")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-DJ").click()
    expect(cashier_tab.locator("#item-loading")).to_have_text("")
    expect(material_input).to_have_value("4.000")
    material_input.fill("1.500")
    expect(cashier_tab.locator("#add-line")).to_be_enabled(timeout=15000)
    cashier_tab.locator("#add-line").click()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(2)
    expect(cashier_tab.locator("[data-cart-material-quantity]")).to_have_text("8.250 MTR")
    # MAT-05A/B: actual cashier checkout uses the consolidated requirement
    # and existing stock; the response must contain no supplier or cost fields.
    def full_material_preview(response):
        return (urlparse(response.url).path=="/pos/book" and response.request.method=="POST"
                and "scheduleOnly" not in (response.request.post_data or "")
                and "preview" in (response.request.post_data or ""))
    with cashier_tab.expect_response(full_material_preview,timeout=30000) as stock_response:
        cashier_tab.locator("#preview-delivery").click()
    assert stock_response.value.status==200,stock_response.value.text()
    stock_rows=stock_response.value.json()["materialStock"]
    assert len(stock_rows)==1 and stock_rows[0]["requiredQuantity"]==8.25,stock_rows
    assert set(stock_rows[0]) <= {"materialId","name","nameAr","unitCode","decimalPlaces","requiredQuantity","availableQuantity","outstandingQuantity","uncommittedQuantity"},stock_rows
    expect(cashier_tab.locator("#quote-material-stock")).to_be_visible()
    expect(cashier_tab.locator("#quote-material-stock-list")).to_contain_text("Required: 8.250 MTR")
    expect(cashier_tab.locator("#quote-material-stock-list")).to_contain_text(f'In stock: {stock_rows[0]["availableQuantity"]:.3f} MTR')
    assert abs(stock_rows[0]["uncommittedQuantity"]-max(0,stock_rows[0]["availableQuantity"]-stock_rows[0]["outstandingQuantity"]))<0.00001,stock_rows
    if stock_rows[0]["outstandingQuantity"]>0:
        expect(cashier_tab.locator("[data-material-demand]")).to_contain_text(f'Uncommitted stock: {stock_rows[0]["uncommittedQuantity"]:.3f} MTR')
    cashier_tab.locator("#close-delivery-quote").click()
    cashier_tab.locator("#cart-lines tr").nth(1).get_by_role("button",name="Edit",exact=True).click()
    expect(cashier_tab.locator("#item-loading")).to_have_text("")
    material_input.fill("1000000")
    expect(cashier_tab.locator("#add-line")).to_be_enabled(timeout=15000)
    cashier_tab.locator("#add-line").click()
    with cashier_tab.expect_response(full_material_preview,timeout=30000) as shortage_response:
        cashier_tab.locator("#preview-delivery").click()
    assert shortage_response.value.status==200,shortage_response.value.text()
    shortage_rows=shortage_response.value.json()["materialStock"]
    assert len(shortage_rows)==1 and shortage_rows[0]["requiredQuantity"]==1000006.75,shortage_rows
    assert shortage_rows[0]["availableQuantity"]==stock_rows[0]["availableQuantity"],shortage_rows
    assert shortage_rows[0]["availableQuantity"]<shortage_rows[0]["requiredQuantity"]
    shortage=shortage_rows[0]["requiredQuantity"]-shortage_rows[0]["availableQuantity"]
    expect(cashier_tab.locator("[data-material-shortage]")).to_have_text(f"Shortage: {shortage:.3f} MTR")
    cashier_tab.locator('#checkout-method-buttons button[data-method="0"]').click()
    expect(cashier_tab.locator("#book-submit")).to_be_enabled()
    cashier_tab.locator("#close-delivery-quote").click()
    print("PASS: MAT-05 cashier checkout consolidated stock, shortage warning, no cost fields and non-blocking preview")
    cashier_tab.locator("#cart-lines tr").nth(1).get_by_role("button",name="Remove",exact=True).click()
    expect(cashier_tab.locator("[data-cart-material-quantity]")).to_have_text("6.750 MTR")
    cashier_tab.locator("#cart-lines tr").first.get_by_role("button",name="Remove",exact=True).click()
    expect(cashier_tab.locator("#cart-materials")).to_be_hidden()
    print("PASS: MAT-04 item material edit/reopen, consolidation by material ID, remove and empty cart")
    cashier_tab.locator("#product-search").fill("CI-READY")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-READY").click()
    expect(cashier_tab.locator("#item-dialog")).to_be_visible()
    expect(cashier_tab.locator("#line-size")).to_be_visible()
    expect(cashier_tab.locator("#item-materials")).not_to_be_visible()
    print("PASS: MAT-02 POS automatic BOM display, quantity multiplication and ready-made exclusion")
    expect(cashier_tab.locator("#line-colour")).to_be_visible()
    cashier_tab.locator("#line-qty").fill("3")
    expect(cashier_tab.locator("#item-schedule")).to_contain_text("Insufficient ready-made stock",timeout=15000)
    expect(cashier_tab.locator("#add-line")).to_be_disabled()
    cashier_tab.locator("#line-qty").fill("1")
    expect(cashier_tab.locator("#add-line")).to_be_enabled(timeout=15000)
    expect(cashier_tab.locator("#manual-tailor-field")).not_to_be_visible()
    cashier_tab.locator("#add-line").click()
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    cashier_tab.locator("#preview-delivery").click()
    expect(cashier_tab.locator("#delivery-quote-dialog")).to_be_visible()
    cashier_tab.locator('#checkout-method-buttons button[data-method="0"]').click()
    expect(cashier_tab.locator("#book-submit")).to_be_enabled()
    with cashier_tab.expect_response(lambda r: "/pos/book" in r.url and "confirmedQuote" in (r.request.post_data or ""),timeout=30000) as ready_response:
        cashier_tab.locator("#book-submit").click()
    assert ready_response.value.status==200
    assert ready_response.value.json()["invoiceNumber"].startswith("IBD-S-")
    goto("/inventory")
    ready_balance=page.locator("tr[data-stock-balance]").filter(has_text="Ready garment")
    expect(ready_balance.locator("td").nth(3)).to_have_text("2 PCS")
    expect(ready_balance.locator("td").nth(4)).to_have_text("1 PCS")
    print("PASS: ready-made POS browser rejects overselling, books without tailor and deducts stock")
    goto("/inventory/opening")
    page.locator("#opening-item").select_option(label=page.locator("#opening-item option").filter(has_text="CI opening fabric").inner_text())
    expect(page.locator("#opening-quantity")).to_have_attribute("step","0.001")
    page.locator("#opening-quantity").fill("2.5")
    page.locator("#opening-value").fill("5.000")
    page.locator("#opening-notes").fill("Browser opening piece")
    page.get_by_role("button",name="Save opening stock",exact=True).click()
    expect(page.locator("[data-opening-row]").filter(has_text="Browser opening piece")).to_contain_text("2.5 MTR")
    goto("/inventory")
    expect(page.locator("[data-stock-balance]").filter(has_text="CI opening fabric")).to_contain_text("22.25 MTR")
    for restricted in (admin_ctx,cashier_ctx,tailor_ctx):
        assert restricted.request.get(BASE+"/inventory/opening",max_redirects=0).status==403
    print("PASS: opening stock browser adds physical fabric piece and updates balance")

    # SET-01: direct links, same saved values and no duplicate forms.
    goto("/settings")
    settings_nav=page.locator("[data-settings-navigation]")
    expect(settings_nav).to_have_count(1)
    expect(page.locator('[data-settings-section="receipt"]')).to_be_visible()
    expect(page.locator('[data-settings-section="pos"] form')).to_have_count(1)
    settings_nav.get_by_role("link",name="Delivery & shipping",exact=True).click()
    expect(page).to_have_url(BASE+"/settings/delivery#country-policy")
    expect(page.locator('[data-settings-section="calendar"]')).to_be_visible()
    expect(page.locator('[data-settings-section="production"]')).to_be_visible()
    settings_nav.get_by_role("link",name="Payment methods",exact=True).click()
    expect(page).to_have_url(BASE+"/settings?section=payments")
    expect(page.locator('[data-settings-section="payments"] form')).to_have_count(1)
    settings_nav.get_by_role("link",name="POS & orders",exact=True).click()
    expect(page).to_have_url(BASE+"/settings#pos-settings")
    expect(page.locator("#allow-walk-in")).to_have_value("false")
    for restricted in (cashier_ctx,tailor_ctx):
        for path in ("/settings","/settings/delivery","/settings?section=payments"):
            assert restricted.request.get(BASE+path,max_redirects=0).status==403
    print("PASS: SET-01 common settings navigation, direct sections, existing configuration and permissions")
    # Walk-in defaults off. Only the settings-authorized operator can enable it.
    goto("/settings")
    expect(page.locator("#allow-walk-in")).to_have_value("false")
    assert cashier_tab.goto(BASE+"/pos").status==200
    expect(cashier_tab.locator("#fresh-booking")).to_have_attribute("data-walk-in","false")
    form=page.locator('[data-setup="walk-in"]')
    page.locator("#allow-walk-in").select_option("true")
    form.get_by_role("button",name="Save POS settings").click()
    expect(page.locator("#allow-walk-in")).to_have_value("true")
    assert cashier_tab.goto(BASE+"/pos").status==200
    expect(cashier_tab.locator("#fresh-booking")).to_have_attribute("data-walk-in","true")
    cashier_tab.locator("#order-channel").select_option("1")
    cashier_tab.locator("#customer-search").focus()
    cashier_tab.get_by_role("option",name=re.compile("Walk-in Customer")).click()
    expect(cashier_tab.locator("#selected-customer-name")).to_have_text("Walk-in Customer")
    expect(cashier_tab.locator("#customer-list")).to_have_value("0")
    expect(cashier_tab.locator("#walk-in-details")).to_be_visible()
    shipping=cashier_tab.locator('#order-fulfillment option[value="2"]')
    # Native option.disabled is the browser's selection guard; Playwright's
    # generic disabled assertion does not recognize this option element.
    expect(shipping).to_have_attribute("disabled","")
    assert shipping.evaluate("(option) => option.disabled && option.hidden")
    expect(cashier_tab.locator("#order-fulfillment")).to_have_value("1")
    cashier_tab.locator("#walk-in-name").fill("CI guest order")
    cashier_tab.locator("#walk-in-mobile").fill("55501235")
    cashier_tab.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE").click()
    expect(cashier_tab.locator("#add-line")).to_be_enabled(timeout=15000)
    cashier_tab.locator("#add-line").click()
    cashier_tab.locator("#preview-delivery").click()
    expect(cashier_tab.locator("#delivery-quote-dialog")).to_be_visible()
    cashier_tab.locator('#checkout-method-buttons button[data-method="0"]').click()
    expect(cashier_tab.locator("#book-submit")).to_be_disabled()
    expect(cashier_tab.locator("#checkout-guidance")).to_contain_text("Walk-in requires full payment")
    cashier_tab.locator('#checkout-method-buttons button[data-method="4"]').click()
    cashier_tab.locator("#checkout-reference").fill("CI-WALK-IN-FULL")
    expect(cashier_tab.locator("#book-submit")).to_be_enabled()
    with cashier_tab.expect_response(lambda r: "/pos/book" in r.url and "confirmedQuote" in (r.request.post_data or ""),timeout=30000) as guest_response:
        cashier_tab.locator("#book-submit").click()
    assert guest_response.value.status==200,guest_response.value.text()
    assert guest_response.value.json()["payment"]["outstanding"]==0
    expect(cashier_tab.locator("#walk-in-details")).to_be_hidden()
    assert cashier_ctx.request.get(BASE+"/pos/booking-customers",params={"search":"Walk-in Customer","channel":1}).json()==[]
    goto("/settings")
    page.locator("#allow-walk-in").select_option("false")
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator('[data-setup="walk-in"]').get_by_role("button",name="Save POS settings").click()
    expect(page.locator("#allow-walk-in")).to_have_value("false")
    assert cashier_tab.goto(BASE+"/pos").status==200
    expect(cashier_tab.locator("#fresh-booking")).to_have_attribute("data-walk-in","false")
    print("PASS: default-off admin walk-in switch, order-only contact, full payment, disabled again")

    # Mixed HTTP acceptance with the same booking contract used by POS.
    import json, uuid
    goto("/pos")
    token=page.locator('#book-form input[name="__RequestVerificationToken"]').input_value()
    customer=next(x for x in ctx.request.get(BASE+"/pos/booking-customers",params={"search":"55501235","channel":1}).json() if x["countryCode"]=="KW")
    product=next(x for x in ctx.request.get(BASE+"/pos/booking-products",params={"search":"CI-TAILOR-SIMPLE"}).json() if x["code"]=="CI-TAILOR-SIMPLE")
    service=next(x for x in ctx.request.get(BASE+"/pos/booking-alterations").json() if x["name"]=="Dishdasha Sleeve Shortening")
    tailoring=dict(productId=product["id"],quantity=1,sizeId=None,colourId=None,quotedPrice=product["price"],measurements=[])
    alteration=dict(serviceId=service["id"],version=service["version"],quantity=1,price=service["price"],garment="CI mixed garment",instructions="CI mixed order",measurements=[dict(index=0,current=60,target=57)])
    body=dict(__RequestVerificationToken=token,requestKey=str(uuid.uuid4()),customerId=customer["id"],channel=1,fulfillment=1,mixed="true")
    mixed_lines=[dict(kind="product",line=tailoring),dict(kind="alteration",line=alteration)]
    body["payload"]=json.dumps(mixed_lines)
    choices=ctx.request.post(BASE+"/pos/book",form=dict(body,preview="true",scheduleOnly="true",optionsLine=1))
    assert choices.status==200,(choices.status,choices.text())
    if not choices.json()["automaticTailorAssignment"]:
        alteration["tailorId"]=choices.json()["tailorCandidates"][0]["tailorId"]
    body["payload"]=json.dumps(mixed_lines)
    quote=ctx.request.post(BASE+"/pos/book",form=dict(body,preview="true"))
    assert quote.status==200,(quote.status,quote.text())
    q=quote.json()
    assert len(q["lineDates"])==2 and q["grandTotal"]==product["price"]+service["price"],q
    assert q["deliveryDate"]==max(x["deliveryDate"] for x in q["lineDates"]),q
    assert all(x["tailorId"] for x in q["lineDates"]),q
    posted=ctx.request.post(BASE+"/pos/book",form=dict(body,confirmedQuote=q["quote"],paymentMethod=0))
    assert posted.status==200,(posted.status,posted.text())
    mixed_order=posted.json()
    assert mixed_order["grandTotal"]==q["grandTotal"] and mixed_order["id"]>0
    replay=ctx.request.post(BASE+"/pos/book",form=dict(body,confirmedQuote=q["quote"],paymentMethod=0))
    assert replay.status==200 and replay.json()["id"]==mixed_order["id"] and replay.json()["replayed"],replay.text()
    goto("/orders?search="+mixed_order["invoiceNumber"])
    page.locator(f'tr[data-register-invoice="{mixed_order["invoiceNumber"]}"]').get_by_role("link",name="Tailor jobs",exact=True).click()
    expect(page.locator(f'tr[data-job-invoice="{mixed_order["invoiceNumber"]}"]')).to_have_count(2)
    print("PASS: mixed booking API, line dates, two native job cards, one order and idempotent replay")
    # API-01: read-only network baseline in a separate authenticated browser context.
    # Do not log search strings, request bodies, cookies, customer data or tokens.
    from collections import Counter
    from math import ceil
    from statistics import median
    from time import perf_counter
    from urllib.parse import urlparse, parse_qs
    perf_ctx=browser.new_context(ignore_https_errors=True,viewport={"width":1440,"height":1000},storage_state=ctx.storage_state())
    perf_page=perf_ctx.new_page()
    observed=[]
    def observe_pos_request(request):
        url=urlparse(request.url)
        if url.netloc==urlparse(BASE).netloc and url.path.startswith("/pos/"):
            observed.append((request.method,url.path))
    perf_page.on("request",observe_pos_request)
    def catalogue_ready():
        expect(perf_page.locator("#product-grid")).to_have_attribute("aria-busy","false",timeout=15000)
    def request_counts(start):
        return dict(Counter(method+" "+path for method,path in observed[start:]))
    def image_metrics():
        # Resource Timing measures completed same-origin image transfers only.
        # Lazy images outside the viewport and pending requests are not included.
        return perf_page.evaluate("""() => {
            const rows = performance.getEntriesByType('resource').filter(r => {
                const p = new URL(r.name).pathname;
                return p === '/pos/product-photo' || p === '/pos/alteration-photo';
            });
            return {
                completed_resources: rows.length,
                transfer_bytes: rows.reduce((s,r)=>s+r.transferSize,0),
                encoded_body_bytes: rows.reduce((s,r)=>s+r.encodedBodySize,0),
                zero_transfer_nonempty_resources: rows.filter(r=>r.transferSize===0&&r.encodedBodySize>0).length
            };
        }""")
    def load_pos_sample(collect_images=False):
        start=len(observed)
        tick=perf_counter()
        with perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-categories" and r.status==200,timeout=15000), perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-products" and r.status==200,timeout=15000):
            response=perf_page.goto(BASE+"/pos",wait_until="domcontentloaded")
            assert response is not None and response.status==200
        catalogue_ready()
        expect(perf_page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
        elapsed=round((perf_counter()-tick)*1000)
        if collect_images:
            # Timing above deliberately excludes the image-settle observation window.
            perf_page.wait_for_load_state("networkidle",timeout=15000)
        return {"catalogue_ready_ms":elapsed,"requests":request_counts(start),**({"images":image_metrics()} if collect_images else {})}
    try:
        cold=load_pos_sample(collect_images=True)
        warm_first=load_pos_sample(collect_images=True)
        warm_samples=[warm_first]+[load_pos_sample() for _ in range(19)]
        times=sorted(x["catalogue_ready_ms"] for x in warm_samples)
        operations={}
        def begin_operation():
            return len(observed),perf_counter()
        def end_operation(label,start):
            index,tick=start
            operations[label]={"elapsed_ms":round((perf_counter()-tick)*1000),"requests":request_counts(index)}
        start=begin_operation()
        perf_page.locator("#pos-alteration").click()
        catalogue_ready()
        expect(perf_page.locator(f'[data-service-id="{service["id"]}"]')).to_be_visible(timeout=15000)
        end_operation("first_alteration_switch",start)
        start=begin_operation()
        perf_page.locator("#product-search").fill(service["name"])
        catalogue_ready()
        expect(perf_page.locator(f'[data-service-id="{service["id"]}"]')).to_be_visible(timeout=15000)
        end_operation("alteration_local_search",start)
        start=begin_operation()
        perf_page.locator("#pos-tailoring").click()
        catalogue_ready()
        expect(perf_page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
        end_operation("return_to_products",start)
        start=begin_operation()
        perf_page.locator("#pos-alteration").click()
        catalogue_ready()
        expect(perf_page.locator(f'[data-service-id="{service["id"]}"]')).to_be_visible(timeout=15000)
        end_operation("repeat_alteration_switch",start)
        perf_page.locator("#pos-tailoring").click()
        catalogue_ready()
        perf_page.locator("#order-channel").select_option("1")
        start=begin_operation()
        perf_page.locator("#customer-search").fill("55501235")
        perf_page.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
        end_operation("customer_search_select",start)
        start=begin_operation()
        with perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-products" and parse_qs(urlparse(r.url).query).get("search")==["CI-TAILOR-SIMPLE"] and r.status==200,timeout=15000):
            perf_page.locator("#product-search").fill("CI-TAILOR-SIMPLE")
        catalogue_ready()
        perf_tile=perf_page.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE")
        expect(perf_tile).to_be_visible(timeout=15000)
        end_operation("product_search",start)
        for label in ("product_detail_first","product_detail_repeat"):
            start=begin_operation()
            perf_tile.click()
            expect(perf_page.locator("#add-line")).to_be_enabled(timeout=15000)
            end_operation(label,start)
            perf_page.locator("#close-item").click()
            expect(perf_page.locator("#item-dialog")).not_to_be_visible()
        assert operations["product_detail_first"]["requests"].get("GET /pos/booking-item",0)==1,operations
        assert operations["product_detail_repeat"]["requests"].get("GET /pos/booking-item",0)==0,operations
        # An explicit catalogue refresh must force fresh product details.
        with perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-products" and r.status==200,timeout=15000):
            perf_page.locator("#find-product").click()
        catalogue_ready()
        start=begin_operation()
        with perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-item" and r.status==200,timeout=15000):
            perf_tile.click()
        expect(perf_page.locator("#add-line")).to_be_enabled(timeout=15000)
        end_operation("product_detail_after_refresh",start)
        assert operations["product_detail_after_refresh"]["requests"].get("GET /pos/booking-item",0)==1,operations
        perf_page.locator("#close-item").click()
        print("PASS: initial tailoring detail cache, repeated open without request, explicit refresh revalidation")
        category_value=str(product["categoryId"])
        start=begin_operation()
        with perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-products" and parse_qs(urlparse(r.url).query).get("categoryId")==[category_value] and r.status==200,timeout=15000):
            perf_page.locator("#pos-category").select_option(category_value)
        catalogue_ready()
        expect(perf_tile).to_be_visible(timeout=15000)
        end_operation("first_category_filter",start)
        assert operations["first_category_filter"]["requests"].get("GET /pos/booking-products",0)==1,operations
        perf_page.locator("#pos-category").select_option("")
        catalogue_ready()
        start=begin_operation()
        perf_page.locator("#pos-category").select_option(category_value)
        catalogue_ready()
        expect(perf_tile).to_be_visible(timeout=15000)
        end_operation("repeat_category_filter",start)
        assert operations["repeat_category_filter"]["requests"].get("GET /pos/booking-products",0)==0,operations
        start=begin_operation()
        with perf_page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-products" and r.status==200,timeout=15000):
            perf_page.locator("#find-product").click()
        catalogue_ready()
        end_operation("category_explicit_refresh",start)
        assert operations["category_explicit_refresh"]["requests"].get("GET /pos/booking-products",0)==1,operations
        print("PASS: repeated category filter reuses recent page; explicit refresh requests fresh data")
        print("POS NETWORK BASELINE (CI; fresh browser context, not cold server): "+json.dumps({
            "cold_browser":cold,"warm_browser_first":warm_first,
            "warm_catalogue_samples":len(times),"warm_catalogue_p50_ms":median(times),
            "warm_catalogue_p95_ms":times[ceil(0.95*len(times))-1],
            "warm_catalogue_samples_ms":times,
            "warm_catalogue_request_counts":[x["requests"] for x in warm_samples],
            "operations":operations,
            "scope":"read-only browser operations; lazy image bytes are observed completed resources only; no concurrent load"
        }),flush=True)
    finally:
        perf_ctx.close()

    # Real mixed cart: add in both modes, cross-mode edit, and single checkout.
    from time import perf_counter
    timings={}
    started=perf_counter()
    goto("/pos")
    expect(page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
    timings['pos_first_tile_ms']=round((perf_counter()-started)*1000)
    page.locator("#order-channel").select_option("1")
    started=perf_counter()
    page.locator("#customer-search").fill("55501235")
    page.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
    timings['customer_select_ms']=round((perf_counter()-started)*1000)
    # A tile can already be visible on the first page. Wait for the actual
    # filtered request AND its render, not merely an existing matching tile.
    from urllib.parse import urlparse, parse_qs
    started=perf_counter()
    with page.expect_response(lambda r: urlparse(r.url).path=="/pos/booking-products" and parse_qs(urlparse(r.url).query).get("search")==["CI-TAILOR-SIMPLE"] and r.status==200,timeout=15000):
        page.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    expect(page.locator("#product-grid")).to_have_attribute("aria-busy","false")
    product_tile=page.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE")
    expect(product_tile).to_be_visible(timeout=15000)
    timings['product_search_ms']=round((perf_counter()-started)*1000)
    started=perf_counter()
    product_tile.click()
    expect(page.locator("#add-line")).to_be_enabled(timeout=15000)
    page.locator("#add-line").click()
    expect(page.locator("#cart-lines tr")).to_have_count(1)
    timings['product_open_add_ms']=round((perf_counter()-started)*1000)
    started=perf_counter()
    page.locator("#pos-alteration").click()
    service_tile=page.locator(f'[data-service-id="{service["id"]}"]')
    expect(service_tile).to_be_visible(timeout=15000)
    timings['alteration_tab_ms']=round((perf_counter()-started)*1000)
    service_tile.click()
    expect(page.locator("#alt-current-0")).to_have_attribute("inputmode","decimal")
    expect(page.locator("#alt-target-0")).to_have_attribute("inputmode","decimal")
    page.locator("#alt-current-0").fill("60")
    page.locator("#alt-target-0").fill("57")
    page.locator("#alt-garment").fill("Mixed browser garment")
    if not choices.json()["automaticTailorAssignment"]:
        expect(page.locator(f'#manual-tailor option[value="{alteration["tailorId"]}"]')).to_have_count(1,timeout=15000)
        page.locator("#manual-tailor").select_option(str(alteration["tailorId"]))
    expect(page.locator("#add-line")).to_be_enabled(timeout=15000)
    page.locator("#add-line").click()
    expect(page.locator("#cart-lines tr")).to_have_count(2)
    page.locator("#cart-lines tr").nth(0).get_by_role("button",name="Edit",exact=True).click()
    expect(page.locator("#pos-tailoring")).to_have_attribute("aria-pressed","true")
    expect(page.locator("#line-qty")).to_have_value("1")
    page.locator("#line-qty").fill("2")
    expect(page.locator("#add-line")).to_be_enabled(timeout=15000)
    page.locator("#add-line").click()
    expect(page.locator("#cart-lines tr")).to_have_count(2)
    page.locator("#cart-lines tr").nth(1).get_by_role("button",name="Edit",exact=True).click()
    expect(page.locator("#alt-target-0")).to_have_value("57")
    schedule_requests=[]
    def track_schedule(request):
        if urlparse(request.url).path=="/pos/book" and request.method=="POST" and "scheduleOnly" in (request.post_data or ""):
            schedule_requests.append(1)
    page.on("request",track_schedule)
    # A real alteration measurement change must still produce a fresh estimate.
    with page.expect_response(lambda r: urlparse(r.url).path=="/pos/book" and "scheduleOnly" in (r.request.post_data or "") and r.status==200,timeout=15000):
        page.locator("#alt-target-0").fill("56")
    expect(page.locator("#add-line")).to_be_enabled(timeout=15000)
    before_duplicate=len(schedule_requests)
    page.locator("#alt-target-0").dispatch_event("input")
    page.locator("#alt-target-0").dispatch_event("input")
    page.wait_for_timeout(400) # negative assertion spans the 300ms schedule debounce
    assert len(schedule_requests)==before_duplicate,"Duplicate unchanged item estimate request"
    page.locator("#add-line").click()
    page.wait_for_load_state("networkidle",timeout=15000)
    page.locator("#open-order-details").click()
    before_notes=len(schedule_requests)
    page.locator('#book-form textarea[name="notes"]').fill("CI delivery notes do not affect schedule")
    page.wait_for_timeout(400) # negative assertion spans the 150ms cart debounce
    assert len(schedule_requests)==before_notes,"Delivery notes triggered an unchanged schedule"
    page.remove_listener("request",track_schedule)
    print("PASS: changed measurement recalculates; duplicate input and delivery notes do not repeat schedule")
    started=perf_counter()
    with page.expect_response(lambda r: urlparse(r.url).path=="/pos/book" and "preview" in (r.request.post_data or "") and "scheduleOnly" not in (r.request.post_data or "") and r.status==200,timeout=15000) as notes_quote:
        page.locator("#preview-delivery").click()
    assert "CI delivery notes do not affect schedule" in (notes_quote.value.request.post_data or "")
    expect(page.locator("#delivery-quote-dialog")).to_be_visible(timeout=15000)
    timings['mixed_delivery_preview_ms']=round((perf_counter()-started)*1000)
    page.locator('#checkout-method-buttons button[data-method="0"]').click()
    expect(page.locator("#book-submit")).to_be_enabled()
    # Commit on the real server but simulate losing the reply before it reaches the cashier.
    committed=[]
    def drop_booking_reply(route):
        if route.request.method=="POST" and "confirmedQuote" in (route.request.post_data or ""):
            response=route.fetch(timeout=30000)
            assert response.status==200,response.text()
            committed.append(response.json())
            route.abort("connectionreset")
        else:
            route.continue_()
    page.route("**/pos/book",drop_booking_reply)
    started=perf_counter()
    page.locator("#book-submit").click()
    expect(page.locator("#quote-result")).to_contain_text("Connection interrupted",timeout=35000)
    assert len(committed)==1
    page.unroute("**/pos/book",drop_booking_reply)
    expect(page.locator("#book-submit")).to_be_enabled()
    with page.expect_response(lambda r: "/pos/book" in r.url and "confirmedQuote" in (r.request.post_data or ""),timeout=30000) as mixed_response:
        page.locator("#book-submit").click()
    assert mixed_response.value.status==200,mixed_response.value.text()
    saved=mixed_response.value.json()
    assert saved["id"]==committed[0]["id"] and saved["invoiceNumber"]==committed[0]["invoiceNumber"]
    assert saved["replayed"] is True
    timings['mixed_unpaid_booking_recovery_ms']=round((perf_counter()-started)*1000)
    print("PASS: SIMPLE-08B real booking commit, lost reply, same-key retry and same invoice")
    print('POS BENCHMARK (CI browser, one sample per operation): '+json.dumps(timings),flush=True)
    assert round(saved["grandTotal"],3)==round(2*product["price"]+service["price"],3),saved
    expect(page.locator("#cart-lines tr")).to_have_count(0)
    goto("/orders?search="+saved["invoiceNumber"])
    page.locator(f'tr[data-register-invoice="{saved["invoiceNumber"]}"]').get_by_role("link",name="Tailor jobs",exact=True).click()
    expect(page.locator(f'tr[data-job-invoice="{saved["invoiceNumber"]}"]')).to_have_count(2)
    print("PASS: mixed POS cart, both tabs, cross-type editing, one checkout and two job cards")

    # Exercise the actual receipt source and ledger for a paid mixed order, not merely the invoice number.
    from decimal import Decimal
    goto("/pos")
    token=page.locator('#book-form input[name="__RequestVerificationToken"]').input_value()
    paid_body=dict(body,__RequestVerificationToken=token,requestKey=str(uuid.uuid4()))
    paid_preview=ctx.request.post(BASE+"/pos/book",form=dict(paid_body,preview="true"))
    assert paid_preview.status==200,paid_preview.text()
    paid_quote=paid_preview.json()
    total=Decimal(str(paid_quote["grandTotal"]))
    advance=(total/2).quantize(Decimal("0.001"))
    assert 0<advance<total
    paid_request=dict(paid_body,confirmedQuote=paid_quote["quote"],paymentMethod=2,paymentKey=str(uuid.uuid4()),paymentAmount=str(advance),paymentReference="CI-MIXED-ADVANCE")
    started=perf_counter()
    paid_response=ctx.request.post(BASE+"/pos/book",form=paid_request)
    assert paid_response.status==200,paid_response.text()
    paid_order=paid_response.json()
    timings['mixed_advance_booking_api_ms']=round((perf_counter()-started)*1000)
    assert Decimal(str(paid_order["payment"]["outstanding"]))==total-advance
    started=perf_counter()
    goto("/pos/receipt?id="+str(paid_order["id"]))
    receipt=page.locator('[data-receipt]')
    expect(receipt).to_have_attribute("data-receipt",paid_order["invoiceNumber"])
    timings['mixed_html_receipt_ms']=round((perf_counter()-started)*1000)
    expect(receipt.get_by_role("row").filter(has_text=product["name"])).to_have_count(1)
    expect(receipt.get_by_role("row").filter(has_text=service["name"])).to_have_count(1)
    expect(receipt.locator("[data-receipt-total]")).to_have_attribute("data-receipt-total",f"{total:.3f}")
    expect(receipt.locator("[data-receipt-balance]")).to_have_attribute("data-receipt-balance",f"{total-advance:.3f}")
    goto("/payments?invoice="+paid_order["invoiceNumber"])
    page.locator("#method").select_option("2")
    page.locator("#reference").fill("CI-MIXED-BALANCE")
    expect(page.locator("#amount")).to_have_value(f"{total-advance:.3f}")
    payment_key=page.locator('#fresh-payment input[name="requestKey"]').input_value()
    recovery=page.locator("[data-transaction-recovery]")
    storage_key="ibdaa:pending:v2:"+recovery.get_attribute("data-actor")
    received=[]
    def drop_payment_reply(route):
        response=route.fetch(timeout=30000)
        assert response.status==200,response.text()
        received.append(response.json())
        route.abort("connectionreset")
    page.route("**/payments/collect",drop_payment_reply)
    started=perf_counter()
    page.locator("#collect-submit").click()
    expect(page.locator("#payment-result")).to_contain_text("Connection interrupted",timeout=35000)
    assert len(received)==1 and received[0]["outstanding"]==0
    assert page.evaluate("(k)=>JSON.parse(localStorage.getItem(k))",storage_key)=={"kind":2,"key":payment_key}
    page.unroute("**/payments/collect",drop_payment_reply)
    def accept_reload(dialog):
        dialog.accept()
    page.on("dialog",accept_reload)
    page.reload(wait_until="domcontentloaded")
    page.remove_listener("dialog",accept_reload)
    expect(recovery).to_be_visible()
    expect(page.locator("#fresh-payment")).to_have_count(0)
    recovery.locator("[data-recovery-check]").click()
    expect(recovery.locator("[data-recovery-message]")).to_contain_text(paid_order["invoiceNumber"])
    with page.expect_navigation(wait_until="domcontentloaded"):
        recovery.locator("[data-recovery-open]").click()
    expect(page.locator("[data-payment-history] tbody tr")).to_have_count(2)
    assert page.evaluate("(k)=>localStorage.getItem(k)",storage_key) is None
    timings['mixed_balance_collection_recovery_ms']=round((perf_counter()-started)*1000)
    print("PASS: SIMPLE-08B real payment commit, lost reply, refresh, recovery and exactly two ledger entries")
    goto("/pos/receipt?id="+str(paid_order["id"]))
    expect(receipt.locator("[data-receipt-paid]")).to_have_attribute("data-receipt-paid",f"{total:.3f}")
    expect(receipt.locator("[data-receipt-balance]")).to_have_attribute("data-receipt-balance","0.000")
    print("PASS: mixed order advance, balance collection and both lines in one saved receipt")
    # SET-02A: browser round trip for both contact fields; the saved invoice totals remain unchanged.
    goto("/settings")
    brand_form=page.locator('form[data-setup="receipt"]')
    original_site=brand_form.locator('input[name="website"]').input_value()
    original_wa=brand_form.locator('input[name="whatsApp"]').input_value()
    def save_contacts(site,wa):
        brand_form.locator('input[name="website"]').fill(site)
        brand_form.locator('input[name="whatsApp"]').fill(wa)
        brand_form.locator('input[name="confirmed"]').check()
        with page.expect_navigation(wait_until="domcontentloaded"):
            brand_form.locator("button").click()
        expect(brand_form.locator('input[name="website"]')).to_have_value(site)
        expect(brand_form.locator('input[name="whatsApp"]')).to_have_value(wa)
    save_contacts("https://example.com/atelier","+96550001234")
    goto("/pos/receipt?id="+str(paid_order["id"]))
    expect(page.locator("[data-receipt-contacts]")).to_contain_text("https://example.com/atelier")
    expect(page.locator("[data-receipt-contacts]")).to_contain_text("+96550001234")
    custom_qr=page.locator("[data-receipt-website-qr]").get_attribute("src")
    assert custom_qr.startswith("data:image/png;base64,")
    assert base64.b64decode(custom_qr.split(",",1)[1]).startswith(b"\x89PNG\r\n\x1a\n")
    expect(page.locator("[data-receipt-total]")).to_have_attribute("data-receipt-total",f"{total:.3f}")
    goto("/settings")
    save_contacts("","")
    goto("/pos/receipt?id="+str(paid_order["id"]))
    expect(page.locator("[data-receipt-contacts]")).to_have_count(0)
    expect(page.locator("[data-receipt-website-qr]")).to_have_count(0)
    goto("/settings")
    save_contacts(original_site,original_wa)
    goto("/pos/receipt?id="+str(paid_order["id"]))
    if original_site:
        restored_qr=page.locator("[data-receipt-website-qr]").get_attribute("src")
        if original_site!="https://example.com/atelier": assert restored_qr!=custom_qr
    goto("/settings")
    print("PASS: SET-02A/C saved branding, changed QR, optional blank contacts, receipt totals unchanged, original configuration restored")
    # SET-02B: current logo is reused, replace is atomic with brand save, and reset restores default.
    logo_input=brand_form.locator('input[name="logoFile"]')
    logo_input.set_input_files({"name":"shop-logo.png","mimeType":"image/png","buffer":PNG})
    save_contacts(original_site,original_wa)
    logo_src=brand_form.locator("[data-brand-logo]").get_attribute("src")
    assert logo_src=="data:image/png;base64,"+base64.b64encode(PNG).decode()
    goto("/pos/receipt?id="+str(paid_order["id"]))
    expect(page.locator("[data-receipt-logo]")).to_have_attribute("src",logo_src)
    # Linux browser CI checks the authorized links; actual native RDLC PDF
    # rendering with the same custom logo is exercised on the Windows InvoiceSmoke job.
    for paper in ("a4","80mm"):
        link=page.locator(f'a[href*="/pos/receipt-pdf"][href*="paper={paper}"]')
        expect(link).to_have_count(1)
        assert "id="+str(paid_order["id"]) in link.get_attribute("href")
    goto("/settings")
    logo_input.set_input_files({"name":"new-logo.png","mimeType":"image/png","buffer":PNG})
    save_contacts(original_site,original_wa)
    expect(brand_form.locator("[data-brand-logo]")).to_have_attribute("src",logo_src)
    brand_form.locator('input[name="removeLogo"]').check()
    save_contacts(original_site,original_wa)
    expect(brand_form.locator("[data-default-logo]")).to_be_visible()
    goto("/pos/receipt?id="+str(paid_order["id"]))
    expect(page.locator("[data-receipt-logo]")).to_have_count(0)
    expect(page.locator("[data-receipt-total]")).to_have_attribute("data-receipt-total",f"{total:.3f}")
    print("PASS: SET-02B logo upload, replace, preview, PDF links, reset and historical totals")
    # Leave an active synthetic logo in this disposable database for the paired backup/restore check.
    goto("/settings")
    logo_input.set_input_files({"name":"backup-logo.png","mimeType":"image/png","buffer":PNG})
    save_contacts(original_site,original_wa)
    expect(brand_form.locator("[data-brand-logo]")).to_have_attribute("src",logo_src)
    print("POS EXTENDED BENCHMARK (CI, one sample per operation; HTML receipt is not PDF): "+json.dumps(timings),flush=True)

    # Guest setting must govern mixed orders too; no new customer registration.
    guest_body=dict(paid_body,requestKey=str(uuid.uuid4()),customerId=0,walkIn="true")
    denied=ctx.request.post(BASE+"/pos/book",form=dict(guest_body,preview="true"))
    assert denied.status==400,denied.text()
    goto("/settings")
    page.locator("#allow-walk-in").select_option("true")
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator('[data-setup="walk-in"]').get_by_role("button",name="Save POS settings").click()
    expect(page.locator("#allow-walk-in")).to_have_value("true")
    guest_preview=ctx.request.post(BASE+"/pos/book",form=dict(guest_body,preview="true"))
    assert guest_preview.status==200,guest_preview.text()
    guest_quote=guest_preview.json()
    guest_confirm=dict(guest_body,confirmedQuote=guest_quote["quote"])
    rejected=ctx.request.post(BASE+"/pos/book",form=dict(guest_confirm,paymentMethod=0))
    assert rejected.status==400,rejected.text()
    rejected=ctx.request.post(BASE+"/pos/book",form=dict(guest_confirm,paymentMethod=2,paymentKey=str(uuid.uuid4()),paymentAmount=str(advance),paymentReference="CI-MIXED-GUEST-PARTIAL"))
    assert rejected.status==400,rejected.text()
    guest_payment=dict(guest_confirm,paymentMethod=2,paymentKey=str(uuid.uuid4()),paymentAmount=f'{Decimal(str(guest_quote["grandTotal"])):.3f}',paymentReference="CI-MIXED-GUEST-FULL")
    guest_post=ctx.request.post(BASE+"/pos/book",form=guest_payment)
    assert guest_post.status==200,guest_post.text()
    guest_order=guest_post.json()
    assert guest_order["payment"]["outstanding"]==0
    guest_retry=ctx.request.post(BASE+"/pos/book",form=guest_payment)
    assert guest_retry.status==200 and guest_retry.json()["id"]==guest_order["id"] and guest_retry.json()["replayed"],guest_retry.text()
    goto("/pos/receipt?id="+str(guest_order["id"]))
    expect(page.locator("[data-receipt]")).to_contain_text("Walk-in Customer")
    expect(page.locator("[data-receipt-balance]")).to_have_attribute("data-receipt-balance","0.000")
    goto("/settings")
    page.locator("#allow-walk-in").select_option("false")
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator('[data-setup="walk-in"]').get_by_role("button",name="Save POS settings").click()
    expect(page.locator("#allow-walk-in")).to_have_value("false")
    print("PASS: mixed walk-in setting enforcement, unpaid and partial rejection, anonymous full payment and exact retry")

    # The already-confirmed unpaid mixed order can use the common cancellation flow.
    goto("/orders?search="+mixed_order["invoiceNumber"])
    page.locator(f'tr[data-register-invoice="{mixed_order["invoiceNumber"]}"]').locator("[data-cancel-open]").click()
    page.locator('#cancel-order-form textarea[name="reason"]').fill("CI mixed unpaid cancellation")
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator('#cancel-order-form button[type="submit"]').click()
    goto("/payments?invoice="+mixed_order["invoiceNumber"])
    expect(page.locator("[data-order-status]")).to_have_attribute("data-order-status","7")
    print("PASS: common unpaid mixed order cancellation")

    # MAT-04: mixed booking with a mapped tailoring product and native alteration.
    # Verify the actual saved receipt and per-job planned snapshots, not only
    # client-side consolidation. The alteration has no planned material mapping.
    goto("/pos")
    mat_token=page.locator('#book-form input[name="__RequestVerificationToken"]').input_value()
    mat_product=next(x for x in ctx.request.get(BASE+"/pos/booking-products",params={"search":"CI-DJ"}).json() if x["code"]=="CI-DJ")
    mat_details=ctx.request.get(BASE+"/pos/booking-item",params={"id":mat_product["id"],"sizeId":mat04_choices["sizeId"]})
    assert mat_details.status==200,mat_details.text()
    mat_rows=mat_details.json()["materials"]
    assert len(mat_rows)==1 and mat_rows[0]["quantityPerPiece"]==4
    mat_line=dict(mat04_choices,productId=mat_product["id"],quantity=2,quotedPrice=mat_product["price"],materials=[dict(materialId=mat_rows[0]["materialId"],quantityPerPiece=2.25)])
    mat_alt=dict(alteration)
    mat_lines=[dict(kind="product",line=mat_line),dict(kind="alteration",line=mat_alt)]
    mat_body=dict(body,__RequestVerificationToken=mat_token,requestKey=str(uuid.uuid4()),payload=json.dumps(mat_lines))
    mat_schedule=ctx.request.post(BASE+"/pos/book",form=dict(mat_body,preview="true",scheduleOnly="true",optionsLine=0))
    assert mat_schedule.status==200,mat_schedule.text()
    if not mat_schedule.json()["automaticTailorAssignment"]:
        mat_line["tailorId"]=mat_schedule.json()["tailorCandidates"][0]["tailorId"]
    mat_bad=[dict(kind="product",line=dict(mat_line,materials=[dict(materialId=mat_rows[0]["materialId"],quantityPerPiece=-1)])),dict(kind="alteration",line=mat_alt)]
    mat_rejected=ctx.request.post(BASE+"/pos/book",form=dict(mat_body,payload=json.dumps(mat_bad),preview="true"))
    assert mat_rejected.status==400,mat_rejected.text()
    mat_body["payload"]=json.dumps(mat_lines)
    mat_preview=ctx.request.post(BASE+"/pos/book",form=dict(mat_body,preview="true"))
    assert mat_preview.status==200,mat_preview.text()
    mat_quote=mat_preview.json()
    assert len(mat_quote["lineDates"])==2
    mat_confirm=dict(mat_body,confirmedQuote=mat_quote["quote"],paymentMethod=0)
    mat_post=ctx.request.post(BASE+"/pos/book",form=mat_confirm)
    assert mat_post.status==200,mat_post.text()
    mat_order=mat_post.json()
    mat_retry=ctx.request.post(BASE+"/pos/book",form=mat_confirm)
    assert mat_retry.status==200 and mat_retry.json()["id"]==mat_order["id"] and mat_retry.json()["replayed"],mat_retry.text()
    goto("/pos/receipt?id="+str(mat_order["id"]))
    expect(page.locator("[data-receipt]")).to_have_attribute("data-receipt",mat_order["invoiceNumber"])
    expect(page.locator("[data-receipt]").get_by_role("row").filter(has_text=mat_product["name"])).to_have_count(1)
    expect(page.locator("[data-receipt]").get_by_role("row").filter(has_text=service["name"])).to_have_count(1)
    mat_order_path="/orders?search="+mat_order["invoiceNumber"]
    goto(mat_order_path)
    page.locator(f'tr[data-register-invoice="{mat_order["invoiceNumber"]}"]').get_by_role("link",name="Tailor jobs",exact=True).click()
    mat_jobs_path=page.url.removeprefix(BASE)
    mat_jobs=page.locator(f'tr[data-job-invoice="{mat_order["invoiceNumber"]}"]')
    expect(mat_jobs).to_have_count(2)
    mat_jobs.filter(has_text="CI-DJ").get_by_role("link",name="Job card",exact=True).click()
    mat_card_path=page.url.removeprefix(BASE)
    expect(page.locator("[data-job-material-plan]")).to_contain_text("4.5 MTR")
    management_language("ar-KW",mat_card_path)
    expect(page.locator("[data-job-material-plan]").get_by_role("heading",name="المواد المخططة")).to_be_visible()
    expect(page.locator("[data-job-material-plan]")).to_contain_text("4.5 MTR")
    management_language("en-US",mat_jobs_path)
    page.locator(f'tr[data-job-invoice="{mat_order["invoiceNumber"]}"]').filter(has_not_text="CI-DJ").get_by_role("link",name="Job card",exact=True).click()
    expect(page.locator("[data-job-material-plan]")).to_have_count(0)
    goto(mat_order_path)
    page.locator(f'tr[data-register-invoice="{mat_order["invoiceNumber"]}"]').locator("[data-cancel-open]").click()
    page.locator('#cancel-order-form textarea[name="reason"]').fill("CI release mixed material fixture")
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.locator('#cancel-order-form button[type="submit"]').click()
    goto("/payments?invoice="+mat_order["invoiceNumber"])
    expect(page.locator("[data-order-status]")).to_have_attribute("data-order-status","7")
    print("PASS: MAT-04 mixed material booking, invalid payload rejection, one receipt, bilingual job snapshot, idempotency and cancellation")

    # API-08: synchronized read-only HTTP workload, same authorized cashier
    # identity, five independent HTTP clients. No fake orders or payments.
    from concurrent.futures import ThreadPoolExecutor
    from threading import Barrier
    from time import perf_counter
    from statistics import median
    from math import ceil
    from urllib.parse import urlencode
    from urllib.request import build_opener, HTTPSHandler, HTTPRedirectHandler, Request
    from http.cookiejar import CookieJar
    import json
    cookie_header="; ".join(c["name"]+"="+c["value"] for c in cashier_ctx.cookies(BASE))
    assert cookie_header
    cashier_probe=cashier_ctx.request.get(BASE+"/pos/booking-products",params={"search":"CI-TAILOR-SIMPLE"})
    assert cashier_probe.status==200
    load_product=next(x for x in cashier_probe.json() if x["code"]=="CI-TAILOR-SIMPLE")
    class NoRedirect(HTTPRedirectHandler):
        def redirect_request(self,*args,**kwargs):
            return None
    endpoints=[
        ("categories","/pos/booking-categories"),
        ("catalogue","/pos/booking-products?search="),
        ("product_search","/pos/booking-products?"+urlencode({"search":"CI-TAILOR-SIMPLE"})),
        ("product_details","/pos/booking-item?"+urlencode({"id":load_product["id"],"autoSize":"true"})),
        ("customer_search","/pos/booking-customers?"+urlencode({"search":"55501235","channel":1})),
        ("alteration_catalogue","/pos/booking-alterations?includePolicy=true"),
    ]
    workers=5
    rounds=5
    barrier=Barrier(workers)
    def cashier_workload():
        opener=build_opener(HTTPSHandler(context=raw_tls),NoRedirect())
        timings=[]
        for _ in range(rounds):
            for label,endpoint in endpoints:
                barrier.wait(timeout=30)
                start=perf_counter()
                with opener.open(Request(BASE+endpoint,headers={"Cookie":cookie_header,"Accept-Encoding":"identity","Accept":"application/json"}),timeout=30) as response:
                    assert response.status==200 and "application/json" in response.headers.get("Content-Type",""),label
                    data=json.load(response)
                    if label=="product_search": assert any(x["id"]==load_product["id"] for x in data)
                    elif label=="product_details": assert data["product"]["id"]==load_product["id"]
                    elif label=="customer_search": assert isinstance(data,list) and any(x["countryCode"]=="KW" for x in data)
                    elif label=="alteration_catalogue": assert isinstance(data.get("services"),list)
                    else: assert isinstance(data,list)
                timings.append((label,round((perf_counter()-start)*1000)))
        return timings
    with ThreadPoolExecutor(max_workers=workers) as executor:
        results=list(executor.map(lambda _:cashier_workload(),range(workers)))
    samples=[sample for worker in results for sample in worker]
    assert len(samples)==workers*rounds*len(endpoints)
    metrics={}
    for label,_ in endpoints:
        values=sorted(ms for name,ms in samples if name==label)
        metrics[label]={"samples":len(values),"p50_ms":median(values),"p95_ms":values[ceil(.95*len(values))-1],"max_ms":max(values)}
    print("POS CONCURRENT READ BENCHMARK: "+json.dumps({"clients":workers,"rounds":rounds,"successful_requests":len(samples),"metrics":metrics,"scope":"same authorized cashier identity; parallel HTTP reads only; no concurrent writes"}),flush=True)
    print("PASS: concurrent POS read workload")
    assert not errors, errors
    admin_ctx.close()
    tailor_ctx.close()
    cashier_ctx.close()
    ctx.close()
    browser.close()
