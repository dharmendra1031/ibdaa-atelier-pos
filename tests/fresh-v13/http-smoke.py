import http.cookiejar
import html
import re
import os
import ssl
import time
import urllib.error
import urllib.parse
import urllib.request
from html.parser import HTMLParser

BASE = "https://127.0.0.1:5443"
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None
class Token(HTMLParser):
    def __init__(self):
        super().__init__()
        self.token = None
    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag == "input" and a.get("name") == "__RequestVerificationToken":
            self.token = a.get("value")
def browser():
    jar = http.cookiejar.CookieJar()
    return urllib.request.build_opener(NoRedirect(), urllib.request.HTTPCookieProcessor(jar),
        urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
def req(b, path, data=None):
    encoded = urllib.parse.urlencode(data,doseq=True).encode() if data is not None else None
    try:
        response = b.open(BASE + path, data=encoded, timeout=30)
    except urllib.error.HTTPError as e:
        response = e
    with response:
        return response.code, response.headers, response.read().decode("utf-8", errors="replace")
def check(ok, message):
    if not ok:
        raise RuntimeError(message)
def token(body):
    p = Token()
    p.feed(body)
    check(p.token, "Missing antiforgery token")
    return p.token
def login(b, name, password, expected=302):
    s,h,body = req(b,"/FreshAuth/Login")
    check(s==200 and 'id="loginForm"' in body and "/FreshAuth/Login" in body,"Existing login view not wired")
    payload={"UserName":name,"Password":password,
        "ReturnUrl":"https://example.invalid/","__RequestVerificationToken":token(body)}
    s,h,body = req(b,"/FreshAuth/Login",payload)
    if s==429:
        # All fixture browsers share loopback IP. Respect the real 10/minute
        # fixed window; retry once after the full window, never bypass security.
        print("Login rate limit enforced; retrying after one full window.",flush=True)
        time.sleep(61)
        s,h,body=req(b,"/FreshAuth/Login",payload)
    check(s==expected,"Unexpected login status "+str(s))
    if expected==302:
        check(h.get("Location")=="/FreshAuth/Workspace","Unsafe redirect")
        cookies=h.get_all("Set-Cookie") or []
        fresh=[c.lower() for c in cookies if c.startswith("IbdaaAtelier.Fresh.Session=")]
        check(any("secure" in c and "httponly" in c and "samesite=lax" in c and "path=/freshauth" in c for c in fresh),"Cookie flags")
    return body
anon=browser()
fresh_only = os.environ.get("IBDAA_FRESH_ONLY") == "1"
if fresh_only:
    for alias in ("/", "/Auth/Login", "/Auth/Login/"):
        s,h,_=req(anon,alias)
        check(s==302 and h.get("Location")=="/FreshAuth/Login", "Login alias failed: "+alias)
    for retired in ("/Admin", "/Catalog", "/Categories", "/Customers", "/Home",
                    "/Invoices", "/Language/Set", "/Orders", "/OrderStatus", "/Payments",
                    "/Pos", "/ProductImages", "/ProductSetup", "/Products", "/Refunds",
                    "/Register", "/Reports", "/Services", "/ShopSettings", "/Users",
                    "/api/print-agent/next"):
        check(req(anon,retired)[0]==404, "Legacy GET route exposed: "+retired)
        check(req(anon,retired,{})[0]==404, "Legacy POST route exposed: "+retired)
    check(req(anon,"/Auth/Login",{})[0]==404, "Legacy login POST exposed")
else:
    s,_,legacy=req(anon,"/Auth/Login")
    check(s==200 and 'action="/Language/Set"' in legacy and 'action="/Auth/Login"' in legacy,"Legacy login routes changed")
s,h,_=req(anon,"/FreshAuth/Workspace")
check(s==302 and h.get("Location","").startswith(BASE+"/FreshAuth/Login"),"Anonymous workspace accepted")
s,_,_=req(anon,"/FreshAuth/Login",{"UserName":"ci-auth-owner","Password":"wrong"})
check(s==400,"Missing antiforgery accepted")
bad=login(browser(),"ci-auth-owner","wrong-password",200)
check("Invalid username or password." in bad and "wrong-password" not in bad,"Unsafe error response")
login(browser(),"ci-auth-inactive",os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"],200)
a,b=browser(),browser()
for client in (a,b):
    login(client,"ci-auth-cashier",os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"])
    s,_,body=req(client,"/FreshAuth/Workspace")
    check(s==200 and 'id="fresh-role">Cashier' in body and 'ci-auth-cashier' in body,"Workspace identity")
    check('fresh-workspace-page' in body and 'data-fresh-navigation="true"' in body and 'data-fresh-dashboard="true"' in body,"Professional fresh shell missing")
    check('data-atelier-theme="website"' in body,"Client website theme not bound")
    check(not re.search(r'(?:href|action)="(?:/Pos|/Admin)(?:[/?"#])',body),"Legacy workspace links leaked")
    check('href="/FreshAuth/Pos/Index"' in body,"Fresh POS workspace link missing")
s,h,_=req(a,"/Pos")
if fresh_only:
    check(s==404,"Fresh session entered retired legacy POS")
else:
    check(s==302 and "/Auth/Login" in h.get("Location",""),"Fresh session entered legacy POS")
s,_,_=req(a,"/FreshAuth/Logout",{})
check(s==400,"Logout missing CSRF accepted")
s,_,body=req(a,"/FreshAuth/Workspace")
s,h,_=req(a,"/FreshAuth/SetLanguage",{"culture":"ar-KW","__RequestVerificationToken":token(body)})
check(s==302,"Language change rejected")
s,_,body=req(a,"/FreshAuth/Workspace")
check(s==200 and 'dir="rtl"' in body,"Arabic RTL not applied")
s,h,_=req(a,"/FreshAuth/Logout",{"__RequestVerificationToken":token(body)})
check(s==302 and h.get("Location")=="/FreshAuth/Login","Logout redirect")
for client in (a,b):
    s,_,_=req(client,"/FreshAuth/Workspace")
    check(s==302,"Revoked cookie still accepted")
login(b,"ci-auth-cashier",os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"])
check(req(b,"/FreshAuth/Workspace")[0]==200,"Fresh login after revocation failed")
print("FRESH HTTP SMOKE PASS: existing Login UI response, antiforgery, wrong/inactive login, secure cookie, legacy isolation, Arabic RTL, two-session revocation and renewed login.")

# Customer master: existing authenticated cashier session, no extra login for permitted actor.
s,_,body=req(b,"/FreshAuth/Customers/Index")
check(s==200 and "New customer" in body,"Customer register inaccessible")
s,_,body=req(b,"/FreshAuth/Customers/Create")
check(s==200,"Customer create inaccessible")
form={"Name":"CI New Customer","NameAr":"عميل تجريبي","Mobile":"00965 9876-0001",
      "Area":"CI Area","__RequestVerificationToken":token(body)}
s,h,_=req(b,"/FreshAuth/Customers/Create",form)
check(s==302 and "/FreshAuth/Customers/Index" in h.get("Location",""),"Customer create failed")
s,_,body=req(b,"/FreshAuth/Customers/Index?search=%2B96598760001")
# Check visible table row after HTML entity decoding.
rows = re.findall(r"<tr\b[^>]*>(.*?)</tr>", body, re.S)
matches = [html.unescape(row) for row in rows if "CI New Customer" in row]
check(s==200 and len(matches)==1 and "+96598760001" in matches[0],
      f"Customer search failed: HTTP {s}, matching rows {len(matches)}")
s,_,body=req(b,"/FreshAuth/Customers/Index?search=98760001")
check(s==200 and "CI New Customer" in html.unescape(body),"Local mobile search failed")
s,_,body=req(b,"/FreshAuth/Customers/Index?search=CI%20New")
check(s==200 and "CI New Customer" in html.unescape(body),"Name prefix search failed")
s,_,body=req(b,"/FreshAuth/Customers/Create")
form["Mobile"]="٩٨٧٦٠٠٠١"
form["__RequestVerificationToken"]=token(body)
s,_,body=req(b,"/FreshAuth/Customers/Create",form)
check(s==200 and "already exists" in body,"Duplicate mobile not rejected")
form["Mobile"]="+96698760001"
s,_,body=req(b,"/FreshAuth/Customers/Create",form)
check(s==200 and "valid Kuwait" in body,"Unsupported country accepted")
s,_,_=req(b,"/FreshAuth/Customers/Create",{"Name":"Unauthorized","Mobile":"98760002"})
check(s==400,"Customer CSRF accepted")
tailor=browser()
login(tailor,"ci-auth-tailor",os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"])
s,_,body=req(tailor,"/FreshAuth/Workspace")
check(s==200 and "/FreshAuth/Customers/Index" not in body,"Tailor customer link leaked")
check(req(tailor,"/FreshAuth/Customers/Index")[0]==403,"Tailor contact access accepted")
check(req(tailor,"/FreshAuth/Customers/Create")[0]==403,"Tailor customer creation accepted")
check(req(tailor,"/FreshAuth/Customers/Create",{"Name":"Blocked","Mobile":"98760002","__RequestVerificationToken":token(body)})[0]==403,"Tailor direct write accepted")
check(req(browser(),"/FreshAuth/Customers/Index")[0]==302,"Anonymous customers accepted")
print("CUSTOMER HTTP SMOKE PASS: Kuwait creation, normalized duplicate rejection, exact search, unsupported country, CSRF and tailor/anonymous isolation.")

# Reuse the actual customer row and two form snapshots to verify optimistic concurrency.
s,_,body=req(b,"/FreshAuth/Customers/Index?search=98760001")
row=next(row for row in re.findall(r"<tr\b[^>]*>(.*?)</tr>",body,re.S) if "CI New Customer" in row)
edit_path=html.unescape(re.search(r'href="([^"]*/Edit\?id=\d+)"',row).group(1))
class Inputs(HTMLParser):
    def __init__(self):
        super().__init__()
        self.fields={}
        self.in_country=False
    def handle_starttag(self,tag,attrs):
        a=dict(attrs)
        if tag=="select" and a.get("name")=="CountryCode": self.in_country=True
        if tag=="option" and self.in_country and "selected" in a: self.fields["CountryCode"]=a.get("value","")
        if tag=="input" and a.get("name") in ("CustomerId","Version","Name","NameAr","Mobile","AlternateMobile","Area","Block","Street","House","Apartment","AddressNotes","Notes","CountryCode","OriginalCountryCode","City","District","PostalCode","AdditionalNumber","ShortAddress","__RequestVerificationToken"):
            self.fields[a["name"]]=a.get("value","")
    def handle_endtag(self,tag):
        if tag=="select": self.in_country=False
def edit_form():
    status,_,markup=req(b,edit_path)
    check(status==200,"Edit page inaccessible")
    parser=Inputs()
    parser.feed(markup)
    check(parser.fields.get("Version") and parser.fields.get("CustomerId"),"Missing edit version")
    return parser.fields
first,stale=edit_form(),edit_form()
check(first["Name"]=="CI New Customer" and first["Area"]=="CI Area","Edit form not prefilled")
first["Name"]="CI Edited Customer"
first["Area"]="CI Edited Area"
s,h,_=req(b,"/FreshAuth/Customers/Edit",first)
check(s==302 and "/FreshAuth/Customers/Index" in h.get("Location",""),"Edit save failed")
stale["Name"]="CI Stale Edit"
s,_,body=req(b,"/FreshAuth/Customers/Edit",stale)
check(s==409 and "Reload before editing" in body,"Stale edit not rejected")
current=edit_form()
check(current["Name"]=="CI Edited Customer" and current["Area"]=="CI Edited Area" and current["Version"]!=first["Version"],"Edited values or version mismatch")
s,_,body=req(b,"/FreshAuth/Customers/Create")
second={"Name":"CI Second Customer","Mobile":"98760002","__RequestVerificationToken":token(body)}
check(req(b,"/FreshAuth/Customers/Create",second)[0]==302,"Second customer fixture failed")
current["Mobile"]="٩٨٧٦٠٠٠٢"
s,_,body=req(b,"/FreshAuth/Customers/Edit",current)
check(s==200 and "already exists" in body,"Duplicate edit accepted")
check(edit_form()["Mobile"]=="+96598760001","Duplicate changed stored phone")
check(req(b,"/FreshAuth/Customers/Edit",{"CustomerId":first["CustomerId"]})[0]==400,"Edit missing CSRF accepted")
check(req(tailor,edit_path)[0]==403,"Tailor edit view accepted")
s,_,body=req(tailor,"/FreshAuth/Workspace")
current["__RequestVerificationToken"]=token(body)
check(req(tailor,"/FreshAuth/Customers/Edit",current)[0]==403,"Tailor edit POST accepted")
print("CUSTOMER EDIT HTTP PASS: prefilled edit, atomic save, stale version conflict, duplicate rejection and permission checks.")

# GCC creation and editing with server-side country rules. All values synthetic.
for country,phone,expected in [("SA","0512340001","+966512340001"),("AE","0501234001","+971501234001"),
    ("BH","36123401","+97336123401"),("QA","55123401","+97455123401"),("OM","91234001","+96891234001")]:
    s,_,markup=req(b,"/FreshAuth/Customers/Create")
    check(s==200 and 'name="CountryCode"' in markup,"Country selector missing")
    form={"Name":"CI GCC "+country,"CountryCode":country,"Mobile":phone,"__RequestVerificationToken":token(markup)}
    if country!="OM":
        s,_,body=req(b,"/FreshAuth/Customers/Create",form)
        check(s==200 and "City, district" in html.unescape(body),"Missing address accepted: "+country)
        form.update({"City":"CI City","District":"CI District","Street":"CI Street","House":"1234"})
    if country=="SA":
        form.update({"PostalCode":"1234","AdditionalNumber":"1234","ShortAddress":"ABCD1234"})
        s,_,body=req(b,"/FreshAuth/Customers/Create",form)
        check(s==200 and "postalCode" in body,"Malformed Saudi postal code accepted")
        form.update({"PostalCode":"١٢٣٤٥","House":"١٢٣٤","ShortAddress":"abcd١٢٣٤"})
    if country=="OM":
        s,_,body=req(b,"/FreshAuth/Customers/Create",form)
        check(s==200 and "National ID is required" in body,"Missing Oman ID accepted")
        form["NationalId"]="12345678"
    s,headers,body=req(b,"/FreshAuth/Customers/Create",form)
    check(s==302 and "/FreshAuth/Customers/Index" in headers.get("Location",""),"GCC create failed: "+country)
    check("12345678" not in body and "12345678" not in headers.get("Location",""),"ID exposed")
    s,_,body=req(b,"/FreshAuth/Customers/Index?"+urllib.parse.urlencode({"search":expected}))
    matching=[row for row in re.findall(r"<tr\b[^>]*>(.*?)</tr>",body,re.S) if "CI GCC "+country in row]
    check(s==200 and len(matching)==1 and expected in html.unescape(matching[0]),"GCC search failed: "+country)
    check("12345678" not in body,"ID exposed in register")
    edit_path=html.unescape(re.search(r'href="([^"]*/Edit\?id=\d+)"',matching[0]).group(1))
    current=edit_form()
    check(current["CountryCode"]==country and current["Mobile"]==expected,"GCC edit prefill failed")
    current["Name"]="CI GCC Edited "+country
    if country=="OM":
        s,_,body=req(b,edit_path)
        check("12345678" not in body and 'name="NationalId"' not in body,"ID exposed in edit")
        current["NationalId"]="87654321"
        s,_,body=req(b,"/FreshAuth/Customers/Edit",current)
        check(s==200 and "cannot be changed" in body and "87654321" not in body,"ID mutation accepted or exposed")
        del current["NationalId"]
    check(req(b,"/FreshAuth/Customers/Edit",current)[0]==302,"GCC edit failed: "+country)
    check(edit_form()["Name"]=="CI GCC Edited "+country,"GCC edited name mismatch")
print("GCC CUSTOMER HTTP PASS: five additional countries, required addresses, Saudi patterns, Oman protected ID and edits.")

# Country correction on an existing customer, not duplicate creation. Preserve all later fixtures.
s,_,body=req(b,"/FreshAuth/Customers/Index?search=98760002")
row=next(row for row in re.findall(r"<tr\b[^>]*>(.*?)</tr>",body,re.S) if "CI Second Customer" in row)
edit_path=html.unescape(re.search(r'href="([^"]*/Edit\?id=\d+)"',row).group(1))
original=edit_form()
ae=dict(original,CountryCode="AE",Mobile="0501234001",City="CI City",District="CI District",Street="CI Street",House="10")
s,_,body=req(b,"/FreshAuth/Customers/Edit",ae)
check(s==200 and "already exists" in body,"Country change duplicate accepted")
ae["Mobile"]="0501234002"
check(req(b,"/FreshAuth/Customers/Edit",dict(ae,City=""))[0]==200,"Country change accepted incomplete address")
check(req(b,"/FreshAuth/Customers/Edit",dict(ae,Mobile=original["Mobile"]))[0]==200,"Country change accepted old country phone")
check(req(b,"/FreshAuth/Customers/Edit",ae)[0]==302,"Kuwait to UAE edit failed")
current=edit_form()
check(current["CustomerId"]==original["CustomerId"] and current["CountryCode"]=="AE" and current["Mobile"]=="+971501234002","UAE country readback")
om=dict(current,CountryCode="OM",Mobile="91234002",City="",District="",Street="",House="")
s,_,body=req(b,"/FreshAuth/Customers/Edit",om)
check(s==200 and "National ID is required" in body,"Country transition to Oman without ID")
check(req(b,"/FreshAuth/Customers/Edit",dict(om,NationalId="23456789"))[0]==302,"UAE to Oman edit failed")
current=edit_form()
check(current["CountryCode"]=="OM" and current["CustomerId"]==original["CustomerId"],"Oman country readback")
check("23456789" not in req(b,edit_path)[2],"Transition National ID leaked")
kw=dict(current,CountryCode="KW",Mobile="98760002",Area="",Block="",Street="",House="")
check(req(b,"/FreshAuth/Customers/Edit",kw)[0]==302,"Oman to Kuwait edit failed")
current=edit_form()
check(current["CountryCode"]=="KW" and current["Mobile"]==original["Mobile"] and current["CustomerId"]==original["CustomerId"],"Country roundtrip identity mismatch")
print("CUSTOMER COUNTRY EDIT PASS: KW to AE to OM to KW, duplicate/phone/address/ID validation, stable customer identity.")

# History belongs to the selected customer/order/item; no financial projection.
def hrefs(body, action):
    return [html.unescape(x) for x in re.findall(r'href="([^"]+)"',body) if "/FreshAuth/Customers/"+action+"?" in x]
s,_,body=req(b,"/FreshAuth/Customers/Index?search=CI%20customer")
check(s==200,"Original fixture lookup failed")
row=next(row for row in re.findall(r"<tr\b[^>]*>(.*?)</tr>",body,re.S) if "CI customer" in row and "+96500000000" in html.unescape(row))
history_path=hrefs(row,"History")[0]
s,_,body=req(b,history_path)
check(s==200 and "IBD-S-" in body,"Original invoice history missing")
order_path=hrefs(body,"HistoryOrder")[0]
s,_,body=req(b,order_path)
measure_paths=hrefs(body,"Measurements")
check(s==200 and len(measure_paths)==3,"Order item history mismatch")
pages=[req(b,x) for x in measure_paths]
check(all(x[0]==200 for x in pages),"Measurement history inaccessible")
check(any("100.00" in html.unescape(x[2]) and "cm" in x[2] for x in pages),"Original measurement snapshot missing")
s,_,body=req(b,"/FreshAuth/Customers/Index?search=98760002")
empty_path=hrefs(body,"History")[0]
s,_,body=req(b,empty_path)
check(s==200 and "No orders" in body,"Empty history mismatch")
other_id=urllib.parse.parse_qs(urllib.parse.urlparse(empty_path).query)["id"][0]
def wrong_customer(path):
    base=urllib.parse.urlparse(path)
    params=urllib.parse.parse_qs(base.query)
    params["id"]=[other_id]
    return base.path+"?"+urllib.parse.urlencode(params,doseq=True)
check(req(b,wrong_customer(order_path))[0]==404,"Cross-customer order exposed")
check(req(b,wrong_customer(measure_paths[0]))[0]==404,"Cross-customer measurement exposed")
params=urllib.parse.parse_qs(urllib.parse.urlparse(measure_paths[0]).query)
params["orderId"]=["9223372036854775807"]
check(req(b,"/FreshAuth/Customers/Measurements?"+urllib.parse.urlencode(params,doseq=True))[0]==404,"Cross-order item exposed")
for path in [history_path,order_path,measure_paths[0]]:
    check(req(tailor,path)[0]==403,"Tailor accessed unrestricted history")
    check(req(browser(),path)[0]==302,"Anonymous history access")
admin=browser()
login(admin,"ci-auth-admin",os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"])
check(req(admin,history_path)[0]==403,"Unpermitted admin history access")
print("CUSTOMER HISTORY HTTP PASS: original invoice, three garments, original 100 cm snapshot, empty history and cross-resource/role denials.")

# Product Master: role-gated review, draft-only edit, no activation.
owner_browser=browser()
login(owner_browser,"ci-auth-owner",os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"])
s,_,body=req(owner_browser,"/FreshAuth/Workspace")
check(s==200 and "/FreshAuth/Products/Index" in body,"Catalogue workspace link missing")
s,_,body=req(owner_browser,"/FreshAuth/Products/Index")
check(s==200 and len(re.findall(r"/FreshAuth/Products/Detail\?id=\d+",body))==25,"Catalogue first page count")
seed_products=re.findall(r'href="[^"]*/Products/Detail\?id=(\d+)"[^>]*>([^<]+)</a>',body)
next_paths=re.findall(r'href="([^"]*before=[^"]+)"',body)
check(len(next_paths)==1,"Catalogue next page missing")
s,_,body=req(owner_browser,html.unescape(next_paths[0]))
check(s==200 and len(re.findall(r"/FreshAuth/Products/Detail\?id=\d+",body))==20,"Catalogue second page count")
seed_products+=re.findall(r'href="[^"]*/Products/Detail\?id=(\d+)"[^>]*>([^<]+)</a>',body)
s,_,body=req(owner_browser,"/FreshAuth/Products/Index?search=IBD-WEB-001")
links=re.findall(r'href="([^"]*/Products/Detail\?id=\d+)"',body)
check(s==200 and len(links)==1 and "Al Fursan Djellaba" in body,"Catalogue search mismatch")
product_path=html.unescape(links[0])
s,_,body=req(owner_browser,product_path)
check(s==200 and "20.000" in body and "Chest" in body and "Inactive" in body,"Product detail mismatch")
edit_paths=re.findall(r'href="([^"]*/Products/Edit\?id=\d+)"',body)
check(len(edit_paths)==1,"Draft edit link missing")
product_edit=html.unescape(edit_paths[0])
class ProductInputs(HTMLParser):
    def __init__(self):
        super().__init__(); self.fields={}
    def handle_starttag(self,tag,attrs):
        a=dict(attrs)
        if tag=="input" and a.get("name") in ("ProductId","Version","Name","NameAr","RegularPrice","DiscountPrice","__RequestVerificationToken"):
            self.fields[a["name"]]=a.get("value","")
# Review every original before any synthetic edits or activations.
# This is evidence of the imported seed, not owner approval or current website prices.
import json as seed_json
from pathlib import Path as SeedPath
check(len(seed_products)==45 and len({pid for pid,code in seed_products})==45
      and len({html.unescape(code).strip() for pid,code in seed_products})==45,
      "Original catalogue identity or pagination mismatch")
seed_review=[]
for pid,raw_code in seed_products:
    code=html.unescape(raw_code).strip()
    s,_,markup=req(owner_browser,"/FreshAuth/Products/Edit?id="+pid)
    check(s==200,"Original draft unavailable: "+code)
    parser=ProductInputs();parser.feed(markup)
    fields=parser.fields
    check(all(fields.get(k) for k in ("Name","NameAr","RegularPrice","Version"))
          and fields.get("ProductId")==pid,"Original draft data missing: "+code)
    s,_,markup=req(owner_browser,"/FreshAuth/Products/ActivationReview?id="+pid)
    results=dict(re.findall(r'data-check="([^"]+)" data-result="([^"]+)"',markup))
    check(s==200 and len(results)==14 and set(results.values())<={"pass","blocked"}
          and results.get("release")=="blocked" and results.get("manual-review")=="blocked",
          "Original publication review mismatch: "+code)
    seed_review.append({"code":code,"name":fields["Name"],"name_ar":fields["NameAr"],
                        "regular_price_kwd":fields["RegularPrice"],
                        "discount_price_kwd":fields.get("DiscountPrice") or None,
                        "checks":results,"client_approved":False})
if os.environ.get("IBDAA_ORIGINAL_PACKAGE"):
    package=seed_json.loads((SeedPath(os.environ["IBDAA_ORIGINAL_PACKAGE"])/"report.json").read_text())
    package_codes={image["product_code"] for image in package["records"] if image["product_code"]}
    check(package_codes=={row["code"] for row in seed_review},"Original package/catalogue identity mismatch")
if os.environ.get("IBDAA_BROWSER_OUTPUT"):
    folder=SeedPath(os.environ["IBDAA_BROWSER_OUTPUT"])
    folder.mkdir(parents=True,exist_ok=True)
    (folder/"original-catalogue-review.json").write_text(seed_json.dumps({
        "source":"isolated CI seed before test edits; not approved live prices",
        "count":len(seed_review),"products":sorted(seed_review,key=lambda row:row["code"])
    },ensure_ascii=False,indent=2),encoding="utf-8")
print("ORIGINAL CATALOGUE REVIEW PASS: 45 distinct inactive drafts, 14 checks each; no product approval or activation.")
def product_form():
    status,_,markup=req(owner_browser,product_edit)
    check(status==200,"Product edit inaccessible")
    parser=ProductInputs();parser.feed(markup)
    check(parser.fields.get("Version"),"Draft rowversion missing")
    return parser.fields
draft,stale=product_form(),product_form()
invalid=dict(draft,RegularPrice="20.000",DiscountPrice="25.000")
check(req(owner_browser,"/FreshAuth/Products/Edit",invalid)[0]==200,"Invalid discount accepted")
draft.update({"Name":"CI Edited Djellaba","RegularPrice":"21.125","DiscountPrice":"19.500"})
check(req(owner_browser,"/FreshAuth/Products/Edit",draft)[0]==302,"Draft update failed")
check(req(owner_browser,"/FreshAuth/Products/Edit",stale)[0]==409,"Stale draft update accepted")
s,_,body=req(owner_browser,product_path)
check(s==200 and "CI Edited Djellaba" in body and "21.125" in body and "19.500" in body and "Inactive" in body,"Draft saved values mismatch")
check(req(owner_browser,"/FreshAuth/Products/Edit",{"ProductId":draft["ProductId"]})[0]==400,"Draft CSRF accepted")
for unauthorized in (b,tailor,admin):
    check(req(unauthorized,"/FreshAuth/Products/Index")[0]==403,"Unpermitted catalogue access")
    check(req(unauthorized,product_edit)[0]==403,"Unpermitted edit page")
    s,_,markup=req(unauthorized,"/FreshAuth/Workspace")
    denied=dict(draft,__RequestVerificationToken=token(markup))
    check(req(unauthorized,"/FreshAuth/Products/Edit",denied)[0]==403,"Unpermitted edit POST")
check(req(browser(),product_path)[0]==302,"Anonymous catalogue detail accepted")
print("PRODUCT MASTER HTTP PASS: 45 draft catalogue records, paging, details, draft price/name update, stale edit, CSRF and role denials.")

# Category and product draft creation: all three product types, parent constraints and atomic audits.
def cat_create(name,ar,kind,parent=None,expected=302):
    path="/FreshAuth/Products/CreateCategory"+("?parentId="+str(parent) if parent else "")
    status,_,markup=req(owner_browser,path)
    check(status==200,"Category form unavailable")
    form={"Name":name,"NameAr":ar,"CategoryType":str(kind),"__RequestVerificationToken":token(markup)}
    if parent: form["ParentId"]=str(parent)
    status,_,markup=req(owner_browser,"/FreshAuth/Products/CreateCategory",form)
    check(status==expected,"Category create status "+str(status))
    return markup
def category_id(name):
    status,_,markup=req(owner_browser,"/FreshAuth/Products/Categories")
    check(status==200,"Category register unavailable")
    rows=[row for row in re.findall(r"<tr\b[^>]*>(.*?)</tr>",markup,re.S) if name+" /" in html.unescape(row)]
    check(len(rows)==1,"Category row missing or duplicate: "+name)
    match=re.search(r"/FreshAuth/Products/Create\?categoryId=(\d+)",rows[0])
    check(match is not None,"Product creation category link missing")
    return int(match.group(1))
cat_create("CI Product Category","فئة منتج تجريبية",1)
root=category_id("CI Product Category")
check("Duplicate category" in cat_create("CI Product Category","فئة منتج تجريبية",1,expected=200),"Duplicate category accepted")
check("Invalid category" in cat_create("CI Wrong Child","فئة خاطئة",2,root,200),"Mismatched parent category accepted")
cat_create("CI Child Category","فئة فرعية تجريبية",1,root)
child=category_id("CI Child Category")
cat_create("CI Service Category","فئة خدمة تجريبية",2)
service_category=category_id("CI Service Category")
def draft_create(category,kind,code,expected=302,price="5.125",discount="",minutes="30"):
    status,_,markup=req(owner_browser,"/FreshAuth/Products/Create?categoryId="+str(category))
    check(status==200,"Product creation form unavailable")
    form={"CategoryId":str(category),"ProductType":str(kind),"ProductCode":code,"Name":"CI "+code,
          "NameAr":"منتج تجريبي "+code,"RegularPrice":price,"DiscountPrice":discount,
          "EstimatedMinutes":minutes,"__RequestVerificationToken":token(markup)}
    status,headers,markup=req(owner_browser,"/FreshAuth/Products/Create",form)
    check(status==expected,"New product response "+str(status)+" for "+code)
    if expected==302:
        status,_,detail=req(owner_browser,headers.get("Location",""))
        check(status==200 and code.upper() in detail and "Inactive" in detail,"Created product detail mismatch")
    return markup
check("Invalid product" in draft_create(root,3,"CI-WRONG",200),"Service in merchandise category accepted")
check("Invalid product" in draft_create(service_category,1,"CI-WRONG",200),"Garment in service category accepted")
check("Invalid product" in draft_create(root,1,"CI-PRICE",200,discount="6.000"),"Invalid price accepted")
draft_create(root,1,"CI-READY")
draft_create(child,2,"CI-MADE")
draft_create(service_category,3,"CI-SERVICE")
check("Duplicate product code" in draft_create(root,1,"ci-ready",200),"Duplicate normalized code accepted")
check(req(owner_browser,"/FreshAuth/Products/Create",{"CategoryId":root})[0]==400,"Product create CSRF accepted")
check(req(owner_browser,"/FreshAuth/Products/CreateCategory",{"CategoryType":1})[0]==400,"Category create CSRF accepted")
for denied_client in (b,tailor,admin):
    check(req(denied_client,"/FreshAuth/Products/Categories")[0]==403,"Unauthorized categories")
    check(req(denied_client,"/FreshAuth/Products/Create?categoryId="+str(root))[0]==403,"Unauthorized product form")
    status,_,markup=req(denied_client,"/FreshAuth/Workspace")
    for action in ("CreateCategory","Create"):
        check(req(denied_client,"/FreshAuth/Products/"+action,{"__RequestVerificationToken":token(markup)})[0]==403,"Unauthorized draft POST")
print("CATEGORY PRODUCT CREATE HTTP PASS: root and child categories, all three product types, normalized duplicate code, invalid types/prices, CSRF and role denials.")

# Draft measurement and size/colour definitions.
s,_,body=req(owner_browser,"/FreshAuth/Products/Index?search=CI-MADE")
matches=re.findall(r'href="([^"]*/Products/Detail\?id=(\d+))"',body)
check(s==200 and len(matches)==1,"Draft product lookup")
made_id=matches[0][1]
def add_measure(scope,category,code,kind,expected=302,**extra):
    s,_,markup=req(owner_browser,"/FreshAuth/Products/AddMeasurement?id="+str(scope)+"&categoryScope="+str(category).lower())
    check(s==200,"Measurement form unavailable")
    form={"ScopeId":str(scope),"CategoryScope":str(category).lower(),"FieldCode":code,"Name":code,"NameAr":"قياس "+code,
          "InputType":str(kind),"Unit":"cm" if kind==1 else "","DisplayOrder":"1","IsRequired":"true",
          "__RequestVerificationToken":token(markup)}
    form.update(extra)
    s,_,body=req(owner_browser,"/FreshAuth/Products/AddMeasurement",form)
    check(s==expected,"Measurement response "+str(s)+" for "+code)
    return body
add_measure(child,True,"CI_CHEST",1,MinValue="30",MaxValue="180")
check("Duplicate field code" in add_measure(made_id,False,"ci_chest",1,200),"Inherited duplicate accepted")
check("Invalid measurement" in add_measure(made_id,False,"CI_INVALID",1,200,MinValue="100",MaxValue="20"),"Invalid numeric limits accepted")
add_measure(made_id,False,"CI_NOTES",2)
check("Invalid measurement" in add_measure(made_id,False,"CI_INVALID",3,200,Choices="Classic\nClassic"),"Duplicate choices accepted")
add_measure(made_id,False,"CI_STYLE",3,Choices="Classic\nModern")
def add_option(kind,name,ar,hex="",expected=302):
    s,_,markup=req(owner_browser,"/FreshAuth/Products/AddOption?id="+made_id)
    check(s==200,"Option form unavailable")
    form={"ProductId":made_id,"OptionType":str(kind),"Name":name,"NameAr":ar,"HexCode":hex,"DisplayOrder":"1",
          "__RequestVerificationToken":token(markup)}
    s,_,body=req(owner_browser,"/FreshAuth/Products/AddOption",form)
    check(s==expected,"Option response "+str(s)+" for "+name)
    return body
check("Invalid option" in add_option(1,"CI Invalid","خطأ","#123ABC",200),"Size with hex accepted")
add_option(1,"CI XL","كبير جدا")
add_option(2,"CI Blue","أزرق","#123abc")
check("Duplicate option" in add_option(1,"CI XL","كبير جدا",expected=200),"Duplicate size accepted")
s,_,body=req(owner_browser,html.unescape(matches[0][0]))
check(s==200 and all(x in body for x in ("CI_CHEST","CI_NOTES","CI_STYLE","CI XL","CI Blue")),"Draft configuration detail missing")
for action in ("AddMeasurement","AddOption"):
    check(req(owner_browser,"/FreshAuth/Products/"+action,{"ScopeId":made_id})[0]==400,"Config CSRF accepted")
    for client in (b,tailor,admin):
        check(req(client,"/FreshAuth/Products/"+action+"?id="+made_id)[0]==403,"Unauthorized config GET")
        s,_,markup=req(client,"/FreshAuth/Workspace")
        check(req(client,"/FreshAuth/Products/"+action,{"__RequestVerificationToken":token(markup)})[0]==403,"Unauthorized config POST")
print("CATALOGUE CONFIG HTTP PASS: numeric/category field, text/selection product fields, duplicate scope, size/colour, CSRF and role denials.")

# Size chart writes: only numeric fields in the selected product/category and actual size.
chart_path="/FreshAuth/Products/SizeChart?id="+made_id
s,_,body=req(owner_browser,chart_path)
check(s==200 and "CI XL" in body and "CI_CHEST" in body and "CI Blue" not in body and "CI_NOTES" not in body and "CI_STYLE" not in body,"Chart scope mismatch")
size_ids=re.findall(r'data-size-id="(\d+)"',body)
measure_ids=re.findall(r'data-measure-id="(\d+)"',body)
check(len(size_ids)==1 and len(measure_ids)==1,"Chart fixture mapping mismatch")
chart_form={"ProductId":made_id,"SizeId":size_ids[0],"MeasurementId":measure_ids[0],"ExpectedValue":"","Value":"102.25","__RequestVerificationToken":token(body)}
for bad in ("0","181","29","100.001"):
    check(req(owner_browser,"/FreshAuth/Products/SaveChart",dict(chart_form,Value=bad))[0]==400,"Invalid chart value accepted: "+bad)
check(req(owner_browser,"/FreshAuth/Products/SaveChart",chart_form)[0]==302,"Chart insert failed")
check(req(owner_browser,"/FreshAuth/Products/SaveChart",chart_form)[0]==409,"Stale chart insert accepted")
s,_,body=req(owner_browser,chart_path)
check(s==200 and 'name="ExpectedValue" value="102.25"' in body,"Chart insert not rendered")
update=dict(chart_form,ExpectedValue="102.25",Value="104.50",__RequestVerificationToken=token(body))
check(req(owner_browser,"/FreshAuth/Products/SaveChart",update)[0]==302,"Chart update failed")
check(req(owner_browser,"/FreshAuth/Products/SaveChart",update)[0]==409,"Stale chart update accepted")
s,_,body=req(owner_browser,chart_path)
check(s==200 and 'name="ExpectedValue" value="104.50"' in body,"Chart update not rendered")
check(req(owner_browser,"/FreshAuth/Products/SaveChart",dict(update,ExpectedValue="104.50",__RequestVerificationToken=token(body)))[0]==302,"Chart no-op failed")
check(req(owner_browser,chart_path+"&sizeId=2147483647")[0]==400,"Foreign chart size GET accepted")
check(req(owner_browser,"/FreshAuth/Products/SaveChart",{"ProductId":made_id})[0]==400,"Chart CSRF accepted")
for client in (b,tailor,admin):
    check(req(client,chart_path)[0]==403,"Unauthorized chart GET")
    s,_,markup=req(client,"/FreshAuth/Workspace")
    check(req(client,"/FreshAuth/Products/SaveChart",dict(update,__RequestVerificationToken=token(markup)))[0]==403,"Unauthorized chart POST")
print("SIZE CHART HTTP PASS: numeric size mapping, insert/update/no-op, stale value rejection, limits, precision, CSRF and role denials.")

# Category field edit through the product context; immutable field code/type/unit.
edit_measure_path="/FreshAuth/Products/EditMeasurement?id="+made_id+"&measurementId="+measure_ids[0]
s,_,body=req(owner_browser,edit_measure_path)
check(s==200 and "Category field" in body and "CI_CHEST" in body,"Measurement edit form scope")
def edit_version(markup):
    match=re.search(r'name="Form.Version"[^>]*value="([0-9A-F]{64})"',markup)
    check(match is not None,"Measurement version missing")
    return match.group(1)
edit_form={"Form.ProductId":made_id,"Form.MeasurementId":measure_ids[0],"Form.Version":edit_version(body),
    "Form.Name":"CI Chest revised","Form.NameAr":"قياس الصدر المعدل","Form.MinValue":"40","Form.MaxValue":"170",
    "Form.IsRequired":"true","Form.DisplayOrder":"2","__RequestVerificationToken":token(body)}
edit_measure_post="/FreshAuth/Products/EditMeasurement"
for bad in ("105","40.001","180"):
    check(req(owner_browser,edit_measure_post,dict(edit_form,**{"Form.MinValue":bad}))[0]==400,"Invalid chart/limit edit accepted")
check(req(owner_browser,edit_measure_post,edit_form)[0]==302,"Measurement edit failed")
check(req(owner_browser,edit_measure_post,edit_form)[0]==409,"Stale measurement edit accepted")
s,_,body=req(owner_browser,edit_measure_path)
check(s==200 and "CI Chest revised" in body,"Measurement edit not rendered")
check(req(owner_browser,edit_measure_post,dict(edit_form,**{"Form.Version":edit_version(body),"__RequestVerificationToken":token(body)}))[0]==302,"Measurement no-op failed")
s,_,body=req(owner_browser,chart_path)
check(s==200 and "CI Chest revised" in body and 'name="ExpectedValue" value="104.50"' in body,"Existing chart changed")
check(req(owner_browser,edit_measure_post,{"Form.ProductId":made_id})[0]==400,"Edit CSRF accepted")
check(req(owner_browser,"/FreshAuth/Products/EditMeasurement?id="+made_id+"&measurementId=2147483647")[0]==404,"Foreign field GET accepted")
for client in (b,tailor,admin):
    check(req(client,edit_measure_path)[0]==403,"Unauthorized measurement edit GET")
    s,_,markup=req(client,"/FreshAuth/Workspace")
    check(req(client,edit_measure_post,dict(edit_form,__RequestVerificationToken=token(markup)))[0]==403,"Unauthorized measurement edit POST")
print("MEASUREMENT EDIT HTTP PASS: category field, stale/no-op, chart limits and preserved chart, CSRF and role denials.")

# Read-only activation review: draft validity is distinct from publication readiness.
def activation_id(code):
    s,_,markup=req(owner_browser,"/FreshAuth/Products/Index?search="+code)
    ids=re.findall(r'href="[^"]*/Products/Detail\?id=(\d+)"',markup)
    check(s==200 and len(ids)==1,"Activation product lookup: "+code)
    return ids[0]
def review(code):
    path="/FreshAuth/Products/ActivationReview?id="+activation_id(code)
    s,_,markup=req(owner_browser,path)
    check(s==200 and "Activation requires confirmation" in markup and "Inactive" in markup,"Activation review response")
    results=dict(re.findall(r'data-check="([^"]+)" data-result="([^"]+)"',markup))
    check(len(results)==14,"Incomplete activation checklist")
    return path,results
made_review,checks=review("CI-MADE")
for key in ("identity","category","price","duration","measurement-required","measurement-valid","options","chart","guide"):
    check(checks.get(key)=="pass","Valid draft check failed: "+key)
for key in ("category-active","configuration-active","image-record","manual-review","release"):
    check(checks.get(key)=="blocked","Premature publication allowed: "+key)
_,ready=review("CI-READY")
check(ready["measurement-required"]=="pass" and ready["image-record"]=="blocked","Ready-made rules mismatch")
_,service=review("CI-SERVICE")
check(service["measurement-required"]=="pass" and service["image-record"]=="pass" and service["duration"]=="pass","Service rules mismatch")
check(service["release"]=="blocked","Service release enabled")
check(req(owner_browser,"/FreshAuth/Products/ActivationReview?id=2147483647")[0]==404,"Missing product review accepted")
check(req(browser(),made_review)[0]==302,"Anonymous activation review accepted")
for client in (b,tailor,admin):
    check(req(client,made_review)[0]==403,"Unauthorized activation review")
print("ACTIVATION REVIEW HTTP PASS: all three product types, draft checks, inactive dependencies, publication blocked and role denials.")

# Gallery is authenticated, reads original bytes from local storage, never the website.
original_id=activation_id("IBD-WEB-001")
gallery_path="/FreshAuth/Products/Gallery?id="+original_id
s,_,body=req(owner_browser,gallery_path)
check(s==200 and "Product gallery" in body and "Local original unavailable" in body,"Gallery fixture missing")
if os.environ.get("IBDAA_ORIGINAL_PACKAGE"):
    import hashlib,json
    from pathlib import Path
    report=json.loads((Path(os.environ["IBDAA_ORIGINAL_PACKAGE"])/"report.json").read_text())
    groups={}
    for image in report["records"]:
        if image["product_code"]:
            groups.setdefault(image["product_code"],[]).append(image)
    verified=0
    first_path=None
    for code,images in groups.items():
        pid=activation_id(code)
        s,_,markup=req(owner_browser,"/FreshAuth/Products/Gallery?id="+pid)
        check(s==200,"Original gallery page: "+code)
        urls=[html.unescape(url) for url in re.findall(r'src="([^"]*/Products/GalleryImage\?[^"]+)"',markup)]
        check(len(urls)==len(images),"Gallery mapping count: "+code)
        expected=[x["sha256"] for x in sorted(images,key=lambda x:x["display_order"])]
        actual=[]
        for url in urls:
            with owner_browser.open(BASE+url,timeout=30) as response:
                check(response.status==200 and response.headers.get_content_type()=="image/webp","Image response")
                actual.append(hashlib.sha256(response.read()).hexdigest())
            first_path=first_path or url
            verified+=1
        check(actual==expected,"Original image bytes or order mismatch: "+code)
    check(verified==191 and len(groups)==45,"Original gallery total mismatch")
    query=urllib.parse.parse_qs(urllib.parse.urlparse(first_path).query)
    query["id"]=[made_id]
    check(req(owner_browser,"/FreshAuth/Products/GalleryImage?"+urllib.parse.urlencode(query,doseq=True))[0]==404,"Foreign image exposed")
    for client in (b,tailor,admin):
        check(req(client,first_path)[0]==403,"Unauthorized original image")
    check(req(browser(),first_path)[0]==302,"Anonymous original image")
    print("ORIGINAL GALLERY HTTP PASS: 45 product galleries, 191 original WebP byte hashes/order, cross-product and role denial.")
else:
    check("GalleryImage?" not in body,"Unexpected original fixture")
for client in (b,tailor,admin):
    check(req(client,gallery_path)[0]==403,"Unauthorized gallery")
check(req(browser(),gallery_path)[0]==302,"Anonymous gallery")
check(req(owner_browser,"/FreshAuth/Products/GalleryImage?id="+original_id+"&imageId=2147483647")[0]==404,"Unknown image exposed")
print("GALLERY HTTP PASS: catalogue access restrictions and missing-image protection.")

# Actual scoped activation and POS read/binding, no order posting yet.
service_id=activation_id("CI-SERVICE")
add_measure(service_id,False,"CI_SERVICE_LENGTH",1,MinValue="10",MaxValue="150")
pos_path="/FreshAuth/Pos/Index"
check(req(b,pos_path)[0]==200,"Cashier POS denied")
check(req(owner_browser,pos_path)[0]==200,"Full-permission owner POS denied")
check(req(owner_browser,"/FreshAuth/Pos/Booking")[0]==200,"Full-permission owner booking denied")
check("CI-SERVICE" not in req(b,pos_path)[2],"Draft service visible")
s,_,markup=req(owner_browser,"/FreshAuth/Products/ActivationReview?id="+service_id)
activation={"id":service_id,"confirmed":"true","__RequestVerificationToken":token(markup)}
check(req(owner_browser,"/FreshAuth/Products/Activate",dict(activation,confirmed="false"))[0]==400,"Unconfirmed activation accepted")
check(req(owner_browser,"/FreshAuth/Products/Activate",{"id":service_id,"confirmed":"true"})[0]==400,"Activation CSRF accepted")
check(req(owner_browser,"/FreshAuth/Products/Activate",dict(activation,id=made_id))[0]==400,"Garment without originals activated")
for client in (b,tailor,admin):
    s,_,markup=req(client,"/FreshAuth/Workspace")
    check(req(client,"/FreshAuth/Products/Activate",dict(activation,__RequestVerificationToken=token(markup)))[0]==403,"Unauthorized activation")
check(req(owner_browser,"/FreshAuth/Products/Activate",activation)[0]==302,"Service activation failed")
check(req(owner_browser,"/FreshAuth/Products/Activate",activation)[0]==302,"Activation replay failed")
s,_,markup=req(b,pos_path)
check(s==200 and "CI-SERVICE" in markup and "5.125" in markup and "CI-MADE" not in markup and "IBD-WEB-001" not in markup,"Active POS catalogue mismatch")
s,_,markup=req(b,"/FreshAuth/Pos/Item?id="+service_id)
check(s==200 and "CI_SERVICE_LENGTH" in markup and 'min="10.00"' in markup and 'max="150.00"' in markup,"Dynamic POS field not bound")
check(req(b,"/FreshAuth/Pos/Item?id="+made_id)[0]==404,"Draft POS item exposed")
check(req(b,"/FreshAuth/Pos/Item?id="+service_id+"&sizeId="+size_ids[0])[0]==400,"Foreign size accepted")
check(req(tailor,pos_path)[0]==403,"Tailor POS access")
check(req(browser(),pos_path)[0]==302,"Anonymous POS access")
print("ACTUAL ACTIVATION AND POS HTTP PASS: one approved service activated, cashier active catalogue and numeric fields, replay and permission safeguards.")

# Save the already authenticated synthetic cashier session only for the next CI process.
if os.environ.get("IBDAA_BOOKING_COOKIE_FILE"):
    jar=http.cookiejar.MozillaCookieJar(os.environ["IBDAA_BOOKING_COOKIE_FILE"])
    for handler in b.handlers:
        if isinstance(handler,urllib.request.HTTPCookieProcessor):
            for cookie in handler.cookiejar: jar.set_cookie(cookie)
    jar.save(ignore_discard=True,ignore_expires=True)

# Delivery settings must not require catalogue grants or alter existing order snapshots.
settings="/FreshAuth/Products/DeliverySettings"
s,_,markup=req(owner_browser,settings)
check(s==200 and len(re.findall(r'data-country="[^"]+"',markup))==6,"Country settings page")
kw=re.search(r'<form[^>]*data-country="KW"[^>]*>(.*?)</form>',markup,re.S).group(1)
def hidden(body,name):
    return re.search(r'name="'+name+r'" value="([^"]+)"',body).group(1)
country={"country":hidden(kw,"country"),"expected":hidden(kw,"expected"),"days":"11","shipping":"2.125","__RequestVerificationToken":token(kw)}
save="/FreshAuth/Products/SaveCountryPolicy"
check(req(owner_browser,save,dict(country,days="0"))[0]==400,"Invalid delivery days")
check(req(owner_browser,save,dict(country,shipping="-1"))[0]==400,"Negative shipping")
check(req(owner_browser,save,dict(country,shipping="1.0001"))[0]==400,"Shipping precision")
check(req(owner_browser,save,{"country":country["country"]})[0]==400,"Settings CSRF")
check(req(owner_browser,save,country)[0]==302,"Country policy update")
check(req(owner_browser,save,country)[0]==409,"Stale country policy")
s,_,markup=req(owner_browser,settings)
kw=re.search(r'<form[^>]*data-country="KW"[^>]*>(.*?)</form>',markup,re.S).group(1)
check('value="11"' in kw and 'value="2.125"' in kw,"Updated country values missing")
check(req(owner_browser,save,dict(country,expected=hidden(kw,"expected"),days="10",shipping=""))[0]==302,"Restore Kuwait baseline for booking")
s,_,markup=req(owner_browser,settings)
check(s==200,"Reload settings before calendar edit")
cal=re.search(r'<form[^>]*action="[^"]*/SaveWorkingCalendar"[^>]*>(.*?)</form>',markup,re.S).group(1)
calendar={"calendarVersion":hidden(cal,"calendarVersion"),"workingDays":["0","1","2","3","4","5"],"holidays":"2027-01-01","confirmed":"true","__RequestVerificationToken":token(cal)}
savecal="/FreshAuth/Products/SaveWorkingCalendar"
check(re.fullmatch(r"[0-9A-F]{16}",calendar["calendarVersion"]) is not None,"Calendar form must emit exactly eight rowversion bytes in hex; length="+str(len(calendar["calendarVersion"])))
check(req(owner_browser,savecal,dict(calendar,calendarVersion="Z"*16))[0]==400,"Malformed version accepted")
check(req(owner_browser,savecal,dict(calendar,workingDays=[]))[0]==400,"Empty working week accepted")
check(req(owner_browser,savecal,dict(calendar,holidays="2027-02-30"))[0]==400,"Invalid holiday accepted")
check(req(owner_browser,savecal,dict(calendar,confirmed="false"))[0]==400,"Unconfirmed calendar")
status,_,reply=req(owner_browser,savecal,calendar)
safe=reply if reply in ("Confirm valid working days.","Invalid delivery settings.","Invalid working-day mask.","Invalid calendar version; reload.","Invalid holiday list.","Enter unique holiday dates as YYYY-MM-DD.","Invalid delivery policy or calendar.","Calendar changed; reload.") else "(response withheld)"
check(status==302,"Calendar save HTTP "+str(status)+" "+safe)
s,_,markup=req(owner_browser,settings)
check(s==200 and "2027-01-01" in markup,"Saved holiday missing")
check(req(owner_browser,savecal,calendar)[0]==409,"Stale calendar accepted")
cal=re.search(r'<form[^>]*action="[^"]*/SaveWorkingCalendar"[^>]*>(.*?)</form>',markup,re.S).group(1)
latest_calendar=dict(calendar,calendarVersion=hidden(cal,"calendarVersion"),__RequestVerificationToken=token(cal))
check(latest_calendar["calendarVersion"]!=calendar["calendarVersion"],"Calendar rowversion did not advance")
check(req(owner_browser,savecal,latest_calendar)[0]==302,"Unchanged calendar resubmit failed")
s,_,markup=req(owner_browser,settings)
cal=re.search(r'<form[^>]*action="[^"]*/SaveWorkingCalendar"[^>]*>(.*?)</form>',markup,re.S).group(1)
check(hidden(cal,"calendarVersion")==latest_calendar["calendarVersion"],"No-op calendar edit changed rowversion")
for client in (b,tailor,admin):
    check(req(client,settings)[0]==403,"Unauthorized delivery settings")
check(req(browser(),settings)[0]==302,"Anonymous delivery settings")
print("DELIVERY SETTINGS HTTP PASS: six country policies, KWD precision, working calendar, stale updates, CSRF and role denials.")

setup="/FreshAuth/Products/ShopSetup"
save_setup="/FreshAuth/Products/SaveShopSetup"
def setup_form(attr):
    status,_,page=req(owner_browser,setup)
    check(status==200,"Shop setup page")
    body=re.search(r'<form[^>]*'+attr+r'[^>]*>(.*?)</form>',page,re.S).group(1)
    return {"expected":hidden(body,"expected"),"operation":hidden(body,"operation"),"__RequestVerificationToken":token(body)},body
form,_=setup_form('data-setup="store"')
check(req(owner_browser,save_setup,dict(form,store="BAD CODE"))[0]==400,"Invalid store accepted")
check(req(owner_browser,save_setup,{"operation":"1","store":"CI-STORE"})[0]==400,"Setup CSRF")
check(req(owner_browser,save_setup,dict(form,store="CI-STORE"))[0]==302,"Store update")
check(req(owner_browser,save_setup,dict(form,store="CI-STALE"))[0]==409,"Stale store update")
form,body=setup_form('data-setup="store"')
check('value="CI-STORE"' in body,"Store readback")
form,_=setup_form('data-setup="terminal"')
terminal=dict(form,terminalCode="CI-EXTRA",terminalName="CI Extra POS",paper="1",printer="")
check(req(owner_browser,save_setup,dict(terminal,paper="9"))[0]==400,"Invalid paper type")
check(req(owner_browser,save_setup,terminal)[0]==302,"Terminal creation")
form,_=setup_form('data-setup="terminal"')
check(req(owner_browser,save_setup,dict(terminal,**form))[0]==409,"Duplicate POS code")
form,body=setup_form('data-terminal="CI-EXTRA"')
edit=dict(form,terminalId=hidden(body,"terminalId"),terminalName="CI Edited POS",paper="2",printer="CI Printer")
check(req(owner_browser,save_setup,edit)[0]==302,"Terminal edit")
check(req(owner_browser,save_setup,edit)[0]==409,"Stale terminal edit")
form,body=setup_form('data-terminal="CI-EXTRA"')
check('value="CI Edited POS"' in body and 'value="CI Printer"' in body,"Terminal readback")
status,_,settings_page=req(owner_browser,setup)
check(status==200 and 'data-guided-setup=' not in settings_page and 'data-setup="confirm"' not in settings_page,"Obsolete setup checklist or confirmation visible")
check(req(owner_browser,save_setup,dict(form,operation="4",confirmed="true"))[0]==400,"Obsolete confirmation accepted")
brandform,_=setup_form('data-setup="receipt"')
brand=dict(brandform,businessName="IBDAA Atelier CI",businessNameAr="إبداع أتيليه",address="CI Shop Address",addressAr="عنوان الاختبار",mobile="+96550000000",email="receipt@example.test",footer="CI Receipt Footer",confirmed="true")
check(req(owner_browser,save_setup,dict(brand,confirmed="false"))[0]==400,"Receipt confirmation required")
check(req(owner_browser,save_setup,dict(brand,email="invalid"))[0]==400,"Invalid receipt email")
check(req(owner_browser,save_setup,brand)[0]==302,"Receipt details saved")
check(req(owner_browser,save_setup,brand)[0]==409,"Receipt stale save")
_,brandbody=setup_form('data-setup="receipt"')
check("CI Shop Address" in brandbody and "CI Receipt Footer" in brandbody,"Receipt details readback")
for client in (b,tailor,admin):
    check(req(client,save_setup,brand)[0] in (400,403),"Unauthorized receipt settings")
    check(req(client,setup)[0]==403,"Unauthorized shop setup")
    check(req(client,save_setup,dict(form,confirmed="true"))[0] in (400,403),"Unauthorized setup write")
print("SHOP SETUP HTTP PASS: store, terminal create/edit, no global confirmation, duplicate, stale and access controls.")

staff="/FreshAuth/Staff"
s,_,body=req(owner_browser,staff);check(s==200 and "Staff and permissions" in body,"Staff page missing")
def staff_form(page,kind):
    form=re.search(r'<form[^>]*data-staff="'+kind+r'"[^>]*>(.*?)</form>',page,re.S).group(1)
    return form
pw=os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"]
create={"code":"CI-HTTP-T","userName":"ci-http-tailor","name":"HTTP Test Tailor","password":pw,"role":"5","__RequestVerificationToken":token(staff_form(body,"create"))}
check(req(owner_browser,"/FreshAuth/CreateStaff",dict(create,role="1"))[0]==403,"Second Owner creation accepted")
check(req(owner_browser,"/FreshAuth/CreateStaff",dict(create,role="3"))[0]==403,"Unapproved Manager creation accepted")
s,headers,_=req(owner_browser,"/FreshAuth/CreateStaff",create);check(s==302,"Staff creation failed")
detail=headers["Location"]
check(detail.startswith("/FreshAuth/Staff?id="),"Staff redirect")
check(req(owner_browser,"/FreshAuth/CreateStaff",create)[0]==409,"Duplicate staff accepted")
s,_,body=req(owner_browser,detail);check(s==200,"Staff detail")
form=staff_form(body,"permissions")
fields={"id":hidden(form,"id"),"expectedVersion":hidden(form,"expectedVersion"),"__RequestVerificationToken":token(form)}
check(req(owner_browser,"/FreshAuth/SaveStaffPermissions",dict(fields,permissions=["2"]))[0]==403,"Tailor price escalation")
check(req(owner_browser,"/FreshAuth/SaveStaffPermissions",dict(fields,permissions=["3"]))[0]==400,"Composite permission accepted")
check(req(owner_browser,"/FreshAuth/SaveStaffPermissions",dict(fields,permissions=["8192","16384"]))[0]==302,"Tailor grant")
check(req(owner_browser,"/FreshAuth/SaveStaffPermissions",dict(fields,permissions=["8192"]))[0]==409,"Stale permission accepted")
s,_,body=req(owner_browser,detail)
status=staff_form(body,"status")
change={"id":hidden(status,"id"),"expectedVersion":hidden(status,"expectedVersion"),"active":"false","__RequestVerificationToken":token(status)}
check(req(owner_browser,"/FreshAuth/StaffStatus",change)[0]==302,"Disable staff")
check(req(owner_browser,"/FreshAuth/StaffStatus",dict(change,active="true"))[0]==409,"Stale status accepted")
s,_,body=req(owner_browser,detail)
reset=staff_form(body,"reset")
resetFields={"id":hidden(reset,"id"),"expectedVersion":hidden(reset,"expectedVersion"),"password":pw,"__RequestVerificationToken":token(reset)}
check(req(owner_browser,"/FreshAuth/ResetStaffPassword",resetFields)[0]==302,"Password reset")
s,_,body=req(owner_browser,detail)
status=staff_form(body,"status")
check(hidden(status,"active")=="true","Reset activated disabled staff")
check(req(owner_browser,"/FreshAuth/StaffStatus",{"id":hidden(status,"id"),"expectedVersion":hidden(status,"expectedVersion"),"active":"true","__RequestVerificationToken":token(status)})[0]==302,"Enable staff")
for client in (b,tailor):
    check(req(client,staff)[0]==403,"Unauthorized staff list")
# The existing CI Admin has ManageUsers + DelegatePermissions and only CreateOrder delegable.
# Access to the scoped list is intentional; neither the tailor nor the full cashier fits that ceiling.
s,_,body=req(admin,staff)
check(s==200 and 'data-staff-scope="delegated"' in body,"Existing scoped Admin staff access")
check('data-user="ci-auth-cashier"' not in body and 'data-user="ci-http-tailor"' not in body and 'data-staff="create"' not in body,"Existing Admin exceeded delegated scope")
check(req(admin,detail)[0]==403,"Out-of-scope target detail accepted")
check(req(browser(),staff)[0]==302,"Anonymous staff access")
print("STAFF HTTP PASS: create, explicit grant, owner/tailor ceilings, stale updates, disable/reset/enable, scoped access.")

# A newly created Admin gets no access until Owner grants both management bits and scoped delegation.
s,_,body=req(owner_browser,staff)
delegated_create=dict(create,code="CI-HTTP-DA",userName="ci-http-delegator",name="HTTP Delegated Admin",role="2",__RequestVerificationToken=token(staff_form(body,"create")))
s,h,_=req(owner_browser,"/FreshAuth/CreateStaff",delegated_create)
check(s==302,"Delegated Admin creation")
admin_detail=h["Location"]
delegated=browser()
login(delegated,"ci-http-delegator",pw)
check(req(delegated,staff)[0]==403,"Zero-grant Admin staff access")
s,_,body=req(owner_browser,admin_detail)
form=staff_form(body,"permissions")
admin_fields={"id":hidden(form,"id"),"expectedVersion":hidden(form,"expectedVersion"),"__RequestVerificationToken":token(form)}
check(req(owner_browser,"/FreshAuth/SaveStaffPermissions",dict(admin_fields,permissions=["1048576","2097152","8192","16384"],grantable=["8192","16384"]))[0]==302,"Owner delegated tailor rights")
login(delegated,"ci-http-delegator",pw)
s,_,body=req(delegated,staff)
check(s==200 and 'data-staff-scope="delegated"' in body and 'data-user="ci-http-tailor"' in body,"Admin scoped staff page")
check('data-staff="create"' not in body and 'data-user="ci-auth-cashier"' not in body and 'data-user="ci-http-delegator"' not in body,"Admin staff scope leak")
check(req(delegated,admin_detail)[0]==403,"Admin target escalation")
s,_,body=req(delegated,detail)
check(s==200 and 'data-staff="status"' not in body and 'data-staff="reset"' not in body,"Admin lifecycle controls exposed")
form=staff_form(body,"permissions")
dfields={"id":hidden(form,"id"),"expectedVersion":hidden(form,"expectedVersion"),"__RequestVerificationToken":token(form)}
check(req(delegated,"/FreshAuth/SaveStaffPermissions",dict(dfields,permissions=["8192","2"]))[0]==403,"Admin grant outside ceiling")
check(req(delegated,"/FreshAuth/StaffStatus",dict(dfields,active="false"))[0]==403,"Admin lifecycle denied")
check(req(delegated,"/FreshAuth/ResetStaffPassword",dict(dfields,password=pw))[0]==403,"Admin password reset denied")
check(req(delegated,"/FreshAuth/CreateStaff",dict(delegated_create,__RequestVerificationToken=dfields["__RequestVerificationToken"]))[0]==403,"Admin creation denied")
check(req(delegated,"/FreshAuth/SaveStaffPermissions",dict(dfields,permissions=["8192"]))[0]==302,"Admin delegated permission change")
check(req(delegated,"/FreshAuth/SaveStaffPermissions",dict(dfields,permissions=["8192","16384"]))[0]==409,"Admin stale delegation")
s,_,body=req(delegated,detail)
form=staff_form(body,"permissions")
check(req(delegated,"/FreshAuth/SaveStaffPermissions",{"id":hidden(form,"id"),"expectedVersion":hidden(form,"expectedVersion"),"__RequestVerificationToken":token(form),"permissions":["8192","16384"]})[0]==302,"Restore tailor fixture")
print("ADMIN DELEGATION HTTP PASS: owner-defined scope, actual grant/revoke, stale conflict and lifecycle denials.")

# V50: configure the actual employee created above; disable test skill again
# so the existing booking capacity fixture is not affected.
tailor_path="/FreshAuth/Tailors/Index"
tailor_id=hidden(status,"id")
s,_,body=req(owner_browser,tailor_path+"?id="+tailor_id)
check(s==200 and "Tailor master and skills" in body,"Tailor master missing")
def tailor_form(page,attribute):
    form=re.search(r'<form[^>]*'+attribute+r'[^>]*>(.*?)</form>',page,re.S).group(1)
    return {"id":hidden(form,"id"),"expected":hidden(form,"expected"),"__RequestVerificationToken":token(form)},form
cal,_=tailor_form(body,'data-tailor-calendar="true"')
calendar_post="/FreshAuth/Tailors/SaveCalendar"
save=dict(cal,daily="480",weeklyOff=["5","6"],leave="2027-02-01")
check(req(owner_browser,calendar_post,dict(save,daily="0"))[0]==400,"Invalid capacity")
check(req(owner_browser,calendar_post,dict(save,leave="2027-02-30"))[0]==400,"Invalid leave")
check(req(owner_browser,calendar_post,{"id":tailor_id})[0]==400,"Tailor CSRF")
check(req(owner_browser,calendar_post,save)[0]==302,"Tailor calendar save")
check(req(owner_browser,calendar_post,save)[0]==409,"Stale tailor calendar")
s,_,body=req(owner_browser,tailor_path+"?id="+tailor_id)
check(s==200 and "2027-02-01" in body,"Tailor leave readback")
skill,_=tailor_form(body,'data-skill="'+str(service_category)+'"')
skill_post="/FreshAuth/Tailors/SaveSkill"
change=dict(skill,category=service_category,minutes="45",active="true")
check(req(owner_browser,skill_post,dict(change,minutes="-1"))[0]==400,"Invalid skill minutes")
check(req(owner_browser,skill_post,change)[0]==302,"Tailor skill save")
check(req(owner_browser,skill_post,change)[0]==409,"Stale skill accepted")
s,_,body=req(owner_browser,tailor_path+"?id="+tailor_id)
skill,_=tailor_form(body,'data-skill="'+str(service_category)+'"')
check(req(owner_browser,skill_post,dict(skill,category=service_category,minutes="",active="true"))[0]==302,"Optional minutes rejected")
s,_,body=req(owner_browser,tailor_path+"?id="+tailor_id)
skill,_=tailor_form(body,'data-skill="'+str(service_category)+'"')
check(req(owner_browser,skill_post,dict(skill,category=service_category,minutes="45",active="false"))[0]==302,"Disable skill")
for client in (b,tailor,admin):
    check(req(client,tailor_path)[0]==403,"Unauthorized tailor master")
    check(req(client,calendar_post,save)[0] in (400,403),"Unauthorized tailor write")
check(req(browser(),tailor_path)[0]==302,"Anonymous tailor master")
print("TAILOR MASTER HTTP PASS: calendar, optional skill minutes, stale and permission denials.")

# Reuse the authenticated Owner and Admin sessions in the same disposable HTTPS
# server instead of spending additional requests against the real login limiter.
fixture_path=os.environ.get("IBDAA_BOOKING_COOKIE_FILE")
if fixture_path:
    for suffix,client in ((".owner",owner_browser),(".admin",admin),(".tailor",tailor)):
        path=fixture_path+suffix
        jar=http.cookiejar.MozillaCookieJar(path)
        for handler in client.handlers:
            if isinstance(handler,urllib.request.HTTPCookieProcessor):
                for cookie in handler.cookiejar: jar.set_cookie(cookie)
        fd=os.open(path,os.O_WRONLY|os.O_CREAT|os.O_TRUNC,0o600)
        os.close(fd)
        jar.save(ignore_discard=True,ignore_expires=True)
