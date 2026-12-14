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
    desktop_nav=page.locator(".fresh-app-sidebar [data-fresh-navigation]")
    for module in ("orders","payments","production"):
        expect(desktop_nav.locator(f'a[data-module="{module}"]')).to_be_visible()
        expect(desktop_nav.locator(f'a[data-module="{module}"]')).to_have_count(1)
    expect(page.locator("[data-dashboard-all-orders]")).to_have_attribute("href", "/orders")
    expect(page.locator("[data-dashboard-followup]")).to_have_attribute("href", "/reports")
    print("PASS: direct daily navigation and authorized dashboard shortcuts")
    goto("/settings")
    methods=page.locator('form[data-setup="payment-methods"]')
    expect(methods.locator('input[type=checkbox]:checked')).to_have_count(6)
    methods.locator('#payment-method-3').uncheck()
    methods.locator('#payment-method-5').uncheck()
    with page.expect_navigation(wait_until="domcontentloaded"):
        methods.get_by_role("button",name="Save payment methods").click()
    expect(methods.locator('input[type=checkbox]:checked')).to_have_count(4)
    expect(page.locator("dialog[open]")).to_have_count(0)
    goto("/pos")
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
    search.fill("")
    measurement = sec.locator("[data-measurement-row]")
    expect(measurement).to_contain_text("Length")
    expect(measurement.get_by_label("Code", exact=True)).to_have_count(0)
    expect(measurement.locator("details")).not_to_have_attribute("open", "")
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
    basic.get_by_label("Size required", exact=True).check()
    basic.get_by_label("Colour required", exact=True).check()
    basic.get_by_label("Active", exact=True).check()
    sizes = section("Sizes")
    sizes.locator("select").first.select_option(label="M")
    sizes.get_by_role("button", name="Add selected", exact=True).click()
    expect(page.locator('[data-editor-panel="sizes"]')).to_have_attribute("open", "")
    sizes.get_by_role("button", name="Create new", exact=True).click()
    sizes.locator("summary").click()
    expect(page.locator('[data-editor-panel="sizes"]')).not_to_have_attribute("open", "")
    page.locator("[data-editor-save]").click()
    expect(page.locator('[data-editor-panel="sizes"]')).to_have_attribute("open", "")
    expect(page).to_have_url(BASE+"/products/create")
    sizes.get_by_role("button", name="Remove from this form", exact=True).last.click()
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
    save("/products")
    goto("/products?search=CI%20Auto%20Code%20Garment")
    auto_row=page.get_by_role("row").filter(has_text="CI Auto Code Garment")
    expect(auto_row).to_contain_text(re.compile(r"P-[0-9A-F]{26}"))
    auto_row.get_by_role("link",name="Edit",exact=True).click()
    expect(page.locator("[data-measurement-summary]")).to_have_text("Length · CI Browser cuff")
    # Reproduce the actual POS product click, not only the service or master form.
    goto("/pos")
    page.locator("#product-search").fill("CI-BROWSER")
    tile = page.locator(".fresh-product-tile").filter(has_text="CI-BROWSER")
    expect(tile).to_have_count(1)
    expect(tile.locator("img")).to_be_visible()
    page.wait_for_function("img => img.complete && img.naturalWidth > 0", arg=tile.locator("img").element_handle())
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
    expect(page.locator("#item-error")).to_have_text("")
    expect(page.locator("#add-line")).to_be_enabled()
    check_dialog_actions(page, "#item-dialog", ["#cancel-item", "#add-line"])
    print("PASS: product dialog actions remain within desktop and mobile viewports")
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
    goto("/orders")
    management_row=page.locator("tr[data-register-invoice]").first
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
    assert cashier_tab.goto(BASE + "/pos").status == 200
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
    cashier_tab.locator("#pos-customer-form [data-address-heading]").click()
    expect(cashier_tab.locator("#pos-customer-form #House")).to_be_visible()
    cashier_tab.locator("#pos-customer-cancel").click()
    cashier_tab.locator("#order-channel").select_option("1")
    expect(cashier_tab.locator("#import-website-pdf")).not_to_be_visible()
    expect(cashier_tab.locator("#selected-customer-name")).to_have_text("No customer selected")
    cashier_tab.locator("#customer-search").fill("+96555501235")
    expect(cashier_tab.locator("#customer-results").get_by_role("option").filter(has_text="CI KW")).to_be_visible()
    cashier_tab.locator("#customer-search").press("Enter")
    expect(cashier_tab.locator("#selected-customer-name")).to_have_text("CI KW")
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
    expect(cashier_tab.locator("#line-size")).not_to_be_visible()
    expect(cashier_tab.locator("#line-colour")).not_to_be_visible()
    expect(cashier_tab.locator("#add-line")).to_be_enabled()
    expect(cashier_tab.locator("#item-schedule")).to_contain_text("Estimated delivery:",timeout=15000)
    expect(cashier_tab.locator("#item-schedule")).to_contain_text("Suggested tailor:")
    cashier_tab.locator("#add-line").click()
    expect(cashier_tab.locator("#cart-lines [data-line-delivery]")).to_contain_text(re.compile(r"\d{2}-\d{2}-\d{4}"),timeout=15000)
    expect(cashier_tab.locator("#cart-estimate-label")).to_contain_text("estimate")
    print("PASS: product delivery estimate before cart and item-wise schedule visible before payment")
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    cashier_tab.locator("#new-pos-customer").click()
    expect(cashier_tab.locator("#pos-customer-dialog")).not_to_be_visible()
    expect(cashier_tab.locator("#booking-result")).to_contain_text("Remove the cart items")
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(1)
    expect(cashier_tab.locator("#cart-delivery-date")).to_have_text(re.compile(r"^\d{2}-\d{2}-\d{4}$"), timeout=15000)
    cashier_tab.locator("#preview-delivery").click()
    expect(cashier_tab.locator("#delivery-quote-dialog")).to_be_visible()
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
    expect(cashier_tab.locator("#cart-lines tr")).to_have_count(0)
    assert not separate_collections, separate_collections
    print("PASS: real Cashier POS single confirmation, saved payment, no extra popup, separate invoice request and unchanged POS route")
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
    row.get_by_role("link", name="Job card", exact=True).click()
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
        tailor_tab.locator("form[data-production-update] button").click()
        expect(tailor_tab.locator("p[data-production-status]")).to_have_attribute("data-production-status", str(stage))
        expect(tailor_tab.locator("dialog[open]")).to_have_count(0)
    # Assigned tailor takes, returns and records waste as separate stock events.
    tailor_tab.get_by_role("link",name="Material usage",exact=True).click()
    usage_url=tailor_tab.url
    source=tailor_tab.locator("#usage-source")
    source.select_option(source.locator("option").filter(has_text="CI fabric piece revised").first.get_attribute("value"))
    tailor_tab.locator("#usage-quantity").fill("2")
    tailor_tab.locator("#usage-notes").fill("CI browser take")
    tailor_tab.get_by_role("button",name="Save material entry",exact=True).click()
    issued=tailor_tab.locator("[data-material-usage-row]").filter(has_text="CI browser take")
    expect(issued.locator("td").nth(2)).to_have_text("2 MTR")
    issue_id=issued.get_attribute("data-material-usage-row")
    tailor_tab.locator("#usage-movement").select_option("2")
    tailor_tab.locator("#usage-issue").select_option(issue_id)
    tailor_tab.locator("#usage-quantity").fill("0.5")
    tailor_tab.locator("#usage-notes").fill("CI browser return")
    tailor_tab.get_by_role("button",name="Save material entry",exact=True).click()
    expect(tailor_tab.locator("[data-material-usage-row]").filter(has_text="CI browser return").locator("td").nth(3)).to_have_text("0.5 MTR")
    tailor_tab.locator("#usage-movement").select_option("3")
    tailor_tab.locator("#usage-issue").select_option(issue_id)
    tailor_tab.locator("#usage-quantity").fill("0.25")
    expect(tailor_tab.locator("#usage-notes")).to_have_attribute("required","")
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
    print("PASS: assigned tailor takes and returns material, records waste and cannot view costs")
    expect(tailor_tab.locator("form[data-qc]")).to_have_count(0)
    expect(tailor_tab.locator("[data-labour-cost]")).to_have_count(0)
    assert tailor_ctx.request.get(BASE + "/pos", max_redirects=0).status == 403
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
    assert cashier_tab.goto(BASE + "/payments?invoice=" + invoice).status == 200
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

    print("PASS: assigned Tailor browser stages, Cashier QC and physical handover recording")

    goto("/tailors")
    page.locator('tr[data-tailor="CI-BR-USER"]').get_by_role("link",name="Manage",exact=True).click()
    form=page.locator("form[data-tailor-calendar]")
    original_leave=form.locator('textarea[name="leave"]').input_value()
    form.locator("#add-leave").click()
    expect(form.locator("#leave-status")).to_have_text("Select a leave date first.")
    expect(form.locator("#leave-picker")).to_be_focused()
    form.locator('textarea[name="leave"]').fill("2099-01-01")
    form.locator("#leave-picker").fill("2099-01-01")
    form.locator("#add-leave").click()
    expect(form.locator("#leave-status")).to_have_text("This leave date is already listed.")
    expect(form.locator('textarea[name="leave"]')).to_have_value("2099-01-01")
    form.locator("#leave-picker").fill("2099-01-02")
    form.locator("#add-leave").click()
    expect(form.locator("#leave-status")).to_contain_text("Save tailor configuration")
    expect(form.locator("#leave-picker-display")).to_have_value("")
    expect(form.locator('textarea[name="leave"]')).to_have_value("2099-01-01\n2099-01-02")
    form.locator('textarea[name="leave"]').fill(original_leave)
    form.locator('input[name="hours"]').fill("8")
    form.locator('input[name="extraMinutes"]').fill("15")
    skill=form.locator("[data-skill]").filter(has_text="Browser Category Edited")
    skill.locator('input[type=checkbox]').check()
    skill.locator('input[type=number]').fill("45")
    with page.expect_navigation(wait_until="domcontentloaded"):
        form.get_by_role("button",name="Save tailor configuration",exact=True).click()
    expect(page.locator('input[name="hours"]')).to_have_value("8")
    expect(page.locator('input[name="extraMinutes"]')).to_have_value("15")
    expect(page.locator("[data-skill]").filter(has_text="Browser Category Edited").locator('input[type=checkbox]')).to_be_checked()
    expect(page.locator("dialog[open]")).to_have_count(0)
    print("PASS: tailor working hours and category skills saved together")
    assert cashier_ctx.request.get(BASE+"/settings",max_redirects=0).status==403
    goto("/settings")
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
    goto("/settings")
    assignment=page.locator('form[data-setup="tailor-assignment"]')
    expect(assignment.locator("#automatic-tailor-assignment")).to_be_checked()
    assignment.locator("#automatic-tailor-assignment").uncheck()
    with page.expect_navigation(wait_until="domcontentloaded"):
        assignment.get_by_role("button",name="Save tailor assignment").click()
    expect(assignment.locator("#automatic-tailor-assignment")).not_to_be_checked()
    goto("/pos")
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
    goto("/settings")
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
    page.locator("#holidays").fill("2099-01-01")
    page.locator("#holiday-picker").fill("2099-01-01")
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("This holiday is already listed.")
    page.locator("#holiday-picker").fill("2099-01-02")
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("Date added. Save calendar to apply.")
    expect(page.locator("#holiday-picker-display")).to_have_value("")
    expect(page.locator("#holidays")).to_have_value("2099-01-01\n2099-01-02")
    page.locator("#holidays").fill(original_holidays)
    page.locator('button.language-button[value="ar-KW"]').click()
    expect(page.locator("html")).to_have_attribute("lang", "ar")
    expect(page.locator("html")).to_have_attribute("dir", "rtl")
    goto("/settings/delivery")
    page.locator("#add-holiday").click()
    expect(page.locator("#holiday-status")).to_have_text("اختر تاريخ العطلة أولاً.")
    goto("/pos")
    page.locator("#product-search").fill("CI-TAILOR-SIMPLE")
    page.locator(".fresh-product-tile").filter(has_text="CI-TAILOR-SIMPLE").click()
    expect(page.locator("#item-dialog")).not_to_be_visible()
    expect(page.locator("#customer-search-status")).to_have_text("يرجى اختيار العميل أولاً.")
    expect(page.locator("#customer-search")).to_be_focused()
    page.locator('button.language-button[value="en-US"]').click()
    expect(page.locator("html")).to_have_attribute("lang", "en")
    expect(page.locator("html")).to_have_attribute("dir", "ltr")
    print("PASS: holiday guidance in English and Arabic, Arabic customer-first POS and RTL switch")
    admin_ctx, admin_tab = role_session("ci-admin")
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
    cashier_tab.locator("#customer-search").fill("+96555501235")
    cashier_tab.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
    cashier_tab.locator("#order-channel").select_option("1")
    cashier_tab.locator("#order-fulfillment").select_option("1")
    cashier_tab.locator("#product-search").fill("CI-READY")
    cashier_tab.locator(".fresh-product-tile").filter(has_text="CI-READY").click()
    expect(cashier_tab.locator("#item-dialog")).to_be_visible()
    expect(cashier_tab.locator("#line-size")).to_be_visible()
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

    assert not errors, errors
    admin_ctx.close()
    tailor_ctx.close()
    cashier_ctx.close()
    ctx.close()
    browser.close()
