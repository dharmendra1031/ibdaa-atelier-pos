"""Shared tailor calendar and independent alteration service skills acceptance."""
import os,json,uuid
from datetime import datetime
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
    expect(page).to_have_url(BASE+"/tailors")
    page.locator('tr[data-tailor="CI-USER"] a').click()
    id=page.locator('form[data-tailor-calendar] input[name="id"]').input_value()
    form=page.locator("[data-tailor-calendar]")
    expect(form).to_be_visible()
    token=form.locator('input[name="__RequestVerificationToken"]').input_value()
    skill=form.get_by_label("Dishdasha Sleeve Shortening",exact=False)
    service_id=skill.get_attribute("value")
    # Shared calendar is read from Tailor Master; alteration only changes service skills.
    expect(form.locator('input[name="hours"]')).to_have_value("8")
    expect(form.locator('input[name="extraMinutes"]')).to_have_value("0")
    expect(page.locator("[data-tailor-calendar]")).to_have_count(1)
    expect(page.locator("[data-capacity-dashboard]")).to_have_count(0)
    before_skills=form.locator('input[name="alterationSkills"]:checked').evaluate_all("(items)=>items.map(x=>x.value)")
    form.locator('[data-select-all="alteration"]').check()
    expect(form.locator('input[name="alterationSkills"][data-select-item="true"]:not(:checked)')).to_have_count(0)
    form.locator('[data-select-all="alteration"]').uncheck()
    expect(form.locator('input[name="alterationSkills"][data-select-item="true"]:checked')).to_have_count(0)
    for selected_id in before_skills:
        form.locator(f'input[name="alterationSkills"][value="{selected_id}"]').check()
    assert ctx.request.post(BASE+"/alteration-capacity",form=dict(__RequestVerificationToken=token,id=id,daily=90,skills=service_id),max_redirects=0).status==400
    skill.check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.get_by_role("button",name="Save tailor configuration",exact=True).click()
    assert "/tailors?" in page.url
    expect(form.locator('input[name="hours"]')).to_have_value("8")
    expect(skill).to_be_checked()
    stale=ctx.request.post(BASE+"/alteration-capacity",form=dict(__RequestVerificationToken=token,id=id,skills=service_id),max_redirects=0)
    assert stale.status==409,stale.status
    expect(page.locator('input[name="hours"]')).to_have_value("8")
    expect(page.locator('input[name="extraMinutes"]')).to_have_value("0")
    # Preserve the ordinary tailoring configuration while editing only alteration policy.
    assert page.goto(BASE+"/settings/delivery").status==200
    original_mode=page.locator("#automatic-tailor-assignment").is_checked()
    assert page.goto(BASE+"/settings/alteration").status==200
    expect(page).to_have_url(BASE+"/settings/delivery#alteration-policy")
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
        policy.get_by_role("button",name="Save alteration settings").click()
    expect(page.locator("#alt-assignment")).to_have_value("false")
    expect(page.locator("#alt-kuwait-days")).to_have_value("3")
    expect(page.locator("#alt-gcc-days")).to_have_value("5")
    stale_policy=dict(invalid,kuwaitDays=4)
    assert ctx.request.post(BASE+"/settings/alteration",form=stale_policy,max_redirects=0).status==409
    assert page.goto(BASE+"/settings/delivery").status==200
    assert page.locator("#automatic-tailor-assignment").is_checked()==original_mode
    # Independent region policy previews from one saved alteration draft, with no booking side effects.
    page.goto(BASE+"/pos")
    draft_form=page.locator("#book-form")
    response=ctx.request.get(BASE+"/pos/booking-alterations")
    assert response.status==200
    catalogue=response.json()
    service=next(x for x in catalogue if x["name"]=="Dishdasha Sleeve Shortening")
    draft=ctx.request.post(BASE+"/alteration-booking",form=dict(__RequestVerificationToken=draft_form.locator('input[name="__RequestVerificationToken"]').input_value(),requestKey=str(uuid.uuid4()),customer="CI policy preview",mobile="+96555501234",payload=json.dumps([dict(serviceId=service["id"],version=service["version"],quantity=1,price=service["price"],garment="",instructions="",measurements=[dict(index=0,current=60,target=57)])])),max_redirects=0)
    assert draft.status==302,(draft.status,draft.text())
    url=BASE+draft.headers["location"]
    assert page.goto(url+"&region=KW").status==200
    expect(page.locator("[data-policy-days]")).to_have_text("3")
    kw_date=page.locator("[data-policy-date]").inner_text()
    kw_completion=page.locator("[data-alt-capacity-completion]").inner_text()
    kw_estimate=page.locator("[data-alt-delivery-estimate]").inner_text()
    parse=lambda value: datetime.strptime(value,"%d-%m-%Y").date()
    assert parse(kw_estimate)==max(parse(kw_date),parse(kw_completion))
    # Draft preview must be repeatable without reserving its own capacity.
    page.reload()
    expect(page.locator("[data-alt-capacity-completion]")).to_have_text(kw_completion)
    expect(page.locator("[data-alt-delivery-estimate]")).to_have_text(kw_estimate)
    assert page.goto(url+"&region=GCC").status==200
    expect(page.locator("[data-policy-days]")).to_have_text("5")
    gcc_date=page.locator("[data-policy-date]").inner_text()
    gcc_estimate=page.locator("[data-alt-delivery-estimate]").inner_text()
    assert parse(gcc_estimate)==max(parse(gcc_date),parse(page.locator("[data-alt-capacity-completion]").inner_text()))
    # Removing the only configured service skill must remove the feasible estimate.
    page.goto(BASE+"/tailors?id="+id)
    form=page.locator("[data-tailor-calendar]")
    skill=form.get_by_label("Dishdasha Sleeve Shortening",exact=False)
    skill.uncheck()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.get_by_role("button",name="Save tailor configuration",exact=True).click()
    page.goto(url+"&region=KW")
    expect(page.locator("[data-alt-capacity-unavailable]")).to_be_visible()
    expect(page.locator("[data-alt-delivery-estimate]")).to_have_count(0)
    page.goto(BASE+"/tailors?id="+id)
    page.locator("[data-tailor-calendar]").get_by_label("Dishdasha Sleeve Shortening",exact=False).check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.get_by_role("button",name="Save tailor configuration",exact=True).click()
    page.goto(url+"&region=GCC")
    assert datetime.strptime(gcc_date,"%d-%m-%Y").date()>datetime.strptime(kw_date,"%d-%m-%Y").date()
    expect(page.locator("[data-saved-alteration-draft] .alert-warning")).to_contain_text("Saved draft only")
    # The existing POS endpoint must use the real Customer Master and the separate alteration policy.
    page.goto(BASE+"/pos")
    token=page.locator('#book-form input[name="__RequestVerificationToken"]').input_value()
    customers=ctx.request.get(BASE+"/pos/booking-customers",params={"search":"55501235","channel":1}).json()
    customer=next(x for x in customers if x["countryCode"]=="KW")
    line=dict(serviceId=service["id"],version=service["version"],quantity=1,price=service["price"],garment="CI garment",instructions="CI native POS",measurements=[dict(index=0,current=60,target=57)])
    body=dict(__RequestVerificationToken=token,requestKey=str(uuid.uuid4()),customerId=customer["id"],channel=1,fulfillment=1,alteration="true",payload=json.dumps([line]))
    candidates=ctx.request.post(BASE+"/pos/book",form=dict(body,preview="true",scheduleOnly="true",optionsLine=0))
    assert candidates.status==200,(candidates.status,candidates.text())
    options=candidates.json()["tailorCandidates"]
    assert any(str(x["tailorId"])==id for x in options),options
    line["tailorId"]=int(id)
    body["payload"]=json.dumps([line])
    quote=ctx.request.post(BASE+"/pos/book",form=dict(body,preview="true"))
    assert quote.status==200,(quote.status,quote.text())
    q=quote.json()
    assert q["id"]==0 and q["quote"] and q["lineDates"][0]["tailorId"]==int(id),q
    posted=ctx.request.post(BASE+"/pos/book",form=dict(body,confirmedQuote=q["quote"],paymentMethod=0))
    assert posted.status==200,(posted.status,posted.text())
    order=posted.json()
    assert order["id"]>0 and order["invoiceNumber"].startswith("IBD-S-") and order["grandTotal"]==service["price"],order
    replay=ctx.request.post(BASE+"/pos/book",form=dict(body,confirmedQuote=q["quote"],paymentMethod=0))
    assert replay.status==200 and replay.json()["id"]==order["id"] and replay.json()["replayed"],replay.text()
    print("PASS: common POS native alteration confirmation and idempotent unpaid booking",flush=True)
    # Actual common POS UI; no separate draft screen, no synthetic product, and one order type per cart.
    page.goto(BASE+"/pos")
    page.locator("#order-channel").select_option("1")
    page.locator("#customer-search").fill("55501235")
    page.locator("#find-customer").click()
    page.locator("#customer-results").get_by_role("option").filter(has_text="CI KW").click()
    # Reproduce the reported empty-cart mobile workflow, not just the selected tab state.
    expect(page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
    for _ in range(3):
        page.locator("#pos-alteration").click()
        expect(page.locator(f'[data-service-id="{service["id"]}"]')).to_be_visible(timeout=15000)
        page.locator("#pos-tailoring").click()
        expect(page.locator("#pos-tailoring")).to_have_attribute("aria-pressed","true")
        expect(page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
        expect(page.locator("#product-grid")).to_have_attribute("aria-busy","false")
        expect(page.locator("[data-service-id]")).to_have_count(0)
    page.locator("#pos-alteration").click()
    expect(page.locator("#pos-alteration")).to_have_attribute("aria-pressed","true")
    expect(page.locator(f'[data-service-id="{service["id"]}"]')).to_be_visible(timeout=15000)
    catalogue_requests=[]
    def count_catalogue(request):
        if "/pos/booking-alterations?" in request.url:
            catalogue_requests.append(request.url)
    page.on("request",count_catalogue)
    with page.expect_response(lambda r: "/pos/booking-alterations?" in r.url and r.status==200):
        page.locator("#find-product").click()
    expect(page.locator("#product-grid")).to_have_attribute("aria-busy","false")
    assert len(catalogue_requests)==1,catalogue_requests
    page.locator("#product-search").fill("Dishdasha Sleeve Shortening")
    expect(page.locator("#product-grid")).to_have_attribute("aria-busy","false")
    page.locator(f'[data-service-id="{service["id"]}"]').click()
    expect(page.locator("#item-dialog")).to_be_visible()
    expect(page.locator("#alt-current-0")).to_be_visible()
    assert len(catalogue_requests)==1,catalogue_requests
    page.remove_listener("request",count_catalogue)
    print("PASS: explicit refresh, local search and item open without redundant service catalogue requests",flush=True)
    expect(page.locator("#line-size,#line-colour")).to_have_count(0)
    page.locator("#alt-current-0").fill("60")
    page.locator("#alt-target-0").fill("57")
    page.locator("#alt-garment").fill("CI browser garment")
    page.locator("#alt-instructions").fill("CI browser alteration")
    expect(page.locator(f'#manual-tailor option[value="{id}"]')).to_have_count(1)
    page.locator("#manual-tailor").select_option(id)
    expect(page.locator("#add-line")).to_be_enabled()
    page.locator("#add-line").click()
    expect(page.locator("#cart-lines tr")).to_have_count(1)
    expect(page.locator("#pos-tailoring")).to_be_enabled()
    page.locator("#pos-tailoring").click()
    expect(page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
    expect(page.locator("#cart-lines tr")).to_have_count(1)
    # Edit an alteration while the tailoring catalogue is selected.
    page.locator("#cart-lines").get_by_role("button",name="Edit",exact=True).click()
    expect(page.locator("#alt-current-0")).to_have_value("60")
    expect(page.locator("#alt-target-0")).to_have_value("57")
    page.locator("#alt-target-0").fill("56")
    expect(page.locator("#add-line")).to_be_enabled()
    page.locator("#add-line").click()
    page.locator("#preview-delivery").click()
    expect(page.locator("#delivery-quote-dialog")).to_be_visible()
    page.locator('#checkout-method-buttons button[data-method="0"]').click()
    expect(page.locator("#book-submit")).to_be_enabled()
    page.locator("#book-submit").click()
    expect(page.locator("#booking-result")).to_contain_text("Booked: IBD-S-")
    expect(page.locator("#cart-lines tr")).to_have_count(0)
    expect(page.locator("#pos-tailoring")).to_be_enabled()
    page.locator("#pos-tailoring").click()
    expect(page.locator("#pos-tailoring")).to_have_attribute("aria-pressed","true")
    expect(page.locator("[data-product-id]").first).to_be_visible(timeout=15000)
    expect(page.locator("#product-grid")).to_have_attribute("aria-busy","false")
    print("PASS: common POS alteration browser selection, measurement edit, manual tailor, checkout and reset",flush=True)
    page.goto(BASE+"/tailors?id="+id)
    skill_form=page.locator("[data-tailor-calendar]")
    fields={n:skill_form.locator(f'input[name="{n}"]').input_value() for n in ["__RequestVerificationToken","id"]}
    fields["expected"]=skill_form.locator('input[name="alterationExpected"]').input_value()
    blocked=ctx.request.post(BASE+"/alteration-capacity",form=fields,max_redirects=0)
    assert blocked.status==409,(blocked.status,blocked.text())
    expect(skill_form.get_by_label("Dishdasha Sleeve Shortening",exact=False)).to_be_checked()
    print("PASS: booked native alteration prevents removal of service skill",flush=True)
    # Native reassignment reuses the actual production job card; the alternate need not have the garment category skill.
    page.goto(BASE+"/alteration-capacity")
    from urllib.parse import urlparse,parse_qs
    alternate=parse_qs(urlparse(page.locator('tr[data-tailor="CI-BAL-T1"] a').get_attribute("href")).query)["id"][0]
    unskilled=parse_qs(urlparse(page.locator('tr[data-tailor="CI-BAL-T2"] a').get_attribute("href")).query)["id"][0]
    page.locator('tr[data-tailor="CI-BAL-T1"] a').click()
    page.locator("[data-tailor-calendar]").get_by_label("Dishdasha Sleeve Shortening",exact=False).check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        page.get_by_role("button",name="Save tailor configuration",exact=True).click()
    page.goto(BASE+"/orders?search="+order["invoiceNumber"])
    page.locator(f'tr[data-register-invoice="{order["invoiceNumber"]}"]').get_by_role("link",name="Tailor jobs",exact=True).click()
    page.locator(f'tr[data-job-invoice="{order["invoiceNumber"]}"]').get_by_role("link",name="Job card",exact=True).click()
    job_url=page.url
    card=page.locator("[data-job-card]")
    expect(card).to_contain_text("CI native POS")
    change=page.locator("[data-tailor-reassign]")
    expect(change).to_be_visible()
    expect(change.locator(f'select[name="target"] option[value="{alternate}"]')).to_have_count(1)
    expect(change.locator(f'select[name="target"] option[value="{unskilled}"]')).to_have_count(0)
    fields={n:change.locator(f'input[name="{n}"]').input_value() for n in ["__RequestVerificationToken","id","expected"]}
    bad=ctx.request.post(BASE+"/production/reassign",form=dict(fields,target=unskilled,reason="CI unskilled denial",confirmed="true"),max_redirects=0)
    assert bad.status==400,(bad.status,bad.text())
    due_text=datetime.strptime(q["lineDates"][0]["deliveryDate"],"%Y-%m-%d").strftime("%d-%m-%Y")
    change.locator('select[name="target"]').select_option(alternate)
    change.locator('input[name="reason"]').fill("CI native service reassignment")
    change.locator('input[name="confirmed"]').check()
    with page.expect_navigation(wait_until="domcontentloaded"):
        change.get_by_role("button",name="Confirm change").click()
    expect(card).to_contain_text("Tailor: Balance tailor 1")
    expect(card).to_contain_text("Due date: "+due_text)
    stale=ctx.request.post(BASE+"/production/reassign",form=dict(fields,target=alternate,reason="CI stale",confirmed="true"),max_redirects=0)
    assert stale.status==409,(stale.status,stale.text())
    # MAT-07: complete the real native alteration (no material issued) through the reassigned tailor.
    alt_job_id=card.get_attribute("data-job-card")
    expect(page.locator("[data-job-material-cost]")).to_have_text("—")
    expect(page.locator("[data-job-direct-balance]")).to_have_text("—")
    expect(page.locator("[data-no-material-confirmation]")).to_have_count(0)
    alt_tailor_ctx=browser.new_context(ignore_https_errors=True)
    alt_tailor_page=alt_tailor_ctx.new_page()
    alt_tailor_page.goto(BASE+"/login")
    alt_tailor_page.locator("#UserName").fill("ci-balance-tailor-1")
    alt_tailor_page.locator("#Password").fill(os.environ["IBDAA_CATALOGUE_CI_LOGIN"])
    alt_tailor_page.locator("#loginForm button[type=submit]").click()
    expect(alt_tailor_page).to_have_url(BASE+"/dashboard")
    assert alt_tailor_page.goto(job_url).status==200
    for stage in (2,3,4):
        alt_tailor_page.locator("form[data-production-update] button").click()
        expect(alt_tailor_page.locator("[data-production-status]")).to_have_attribute("data-production-status",str(stage))
    expect(alt_tailor_page.locator("[data-job-material-cost],[data-job-direct-balance],[data-labour]")).to_have_count(0)
    assert page.goto(job_url).status==200
    page.locator("form[data-qc] button[value=true]").click()
    expect(page.locator("[data-production-status]")).to_have_attribute("data-production-status","5")
    expect(page.locator("[data-job-material-cost]")).to_have_text("—")
    labour=page.locator("form[data-labour]")
    expect(labour.locator("[data-no-material-confirmation]")).to_have_value("false")
    labour.locator('input[name="amount"]').fill("1.000")
    labour.locator('input[name="reason"]').fill("CI alteration labour; no shop material used")
    labour.locator("[data-no-material-confirmation]").select_option("true")
    labour.locator('input[name="confirmed"]').check()
    labour.locator("button[type=submit],button:not([type])").click()
    expect(page.locator("[data-job-material-cost]")).to_have_text("0.000")
    expect(page.locator("[data-labour-cost]")).to_have_text("1.000")
    from decimal import Decimal
    expected_balance=f'{Decimal(str(service["price"]))-Decimal("1.000"):.3f}'
    expect(page.locator("[data-job-direct-balance]")).to_have_text(expected_balance)
    assert page.goto(BASE+"/reports/job-profitability?kind=3&costing=1&search="+order["invoiceNumber"]).status==200
    alt_profit=page.locator(f'tr[data-profitability-job="{alt_job_id}"]')
    expect(alt_profit).to_have_count(1)
    expect(alt_profit.locator("td").nth(2)).to_have_text("Alteration")
    expect(alt_profit.locator("td").nth(5)).to_have_text("0.000")
    expect(alt_profit.locator("td").nth(6)).to_have_text("1.000")
    expect(alt_profit.locator("td").nth(7)).to_have_text(expected_balance)
    assert page.goto(BASE+"/reports/job-profitability?kind=3&costing=2&search="+order["invoiceNumber"]).status==200
    expect(page.locator(f'tr[data-profitability-job="{alt_job_id}"]')).to_have_count(0)
    assert alt_tailor_ctx.request.get(BASE+"/reports/job-profitability",max_redirects=0).status==403
    alt_tailor_ctx.close()
    print("PASS: MAT-07 native material-free alteration, actual tailor stages, QC, explicit zero, owner report and pending filter",flush=True)
    # Keep the new skill isolated to this test. Existing tailoring and later management tests remain unchanged.
    print("PASS: native alteration service-skilled reassignment, unchanged delivery, unskilled and stale rejection",flush=True)
    print("PASS: independent Kuwait/GCC policy preview, no final delivery promise",flush=True)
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
