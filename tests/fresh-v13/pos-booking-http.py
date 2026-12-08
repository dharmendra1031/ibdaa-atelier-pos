import http.cookiejar
import html
import re
import os
import ssl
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
    encoded = urllib.parse.urlencode(data).encode() if data is not None else None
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
    s,h,body = req(b,"/login")
    check(s==200 and 'id="loginForm"' in body and "/login" in body,"Existing login view not wired")
    s,h,body = req(b,"/login",{"UserName":name,"Password":password,
        "ReturnUrl":"https://example.invalid/","__RequestVerificationToken":token(body)})
    check(s==expected,"Unexpected login status "+str(s))
    if expected==302:
        check(h.get("Location")=="/dashboard","Unsafe redirect")
        cookies=h.get_all("Set-Cookie") or []
        fresh=[c.lower() for c in cookies if c.startswith("IbdaaAtelier.Session=")]
        check(any("secure" in c and "httponly" in c and "samesite=lax" in c and "path=/;" in c for c in fresh),"Cookie flags")
    return body

import json,uuid
jar=http.cookiejar.MozillaCookieJar(os.environ["IBDAA_BOOKING_COOKIE_FILE"]);jar.load(ignore_discard=True,ignore_expires=True)
b=urllib.request.build_opener(NoRedirect(),urllib.request.HTTPCookieProcessor(jar),urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
s,_,page=req(b,"/pos")
check(s==200 and "Confirm order" in page and 'id="order-channel"' in page and 'form="book-form"' in page and 'id="order-source-buttons"' not in page and 'data-pos-grid="true"' in page and 'fresh-billing-page' in page,"Booking screen")
check('id="pos-category"' in page and 'id="previous-products"' in page and 'id="catalogue-page"' in page,"POS category and page controls")
s,_,category_body=req(b,"/pos/booking-categories");check(s==200 and len(json.loads(category_body))>0,"Active POS categories")
s,_,body=req(b,"/pos/booking-customers?search=96598760001")
check(s==200,"Booking customer search")
customers=json.loads(body);check(len(customers)==1 and customers[0]["name"]=="CI Edited Customer","Customer mapping")
s,_,body=req(b,"/pos/booking-products?search=CI-SERVICE")
check(s==200,"Booking product search");p=json.loads(body)[0]
check(p["price"]==5.125,"Catalogue must return discounted selling price")
for mode in ("products","services"):
    s,_,mode_body=req(b,"/pos/booking-products?search=SERVICE&mode="+mode)
    check(s==200 and (any(x["id"]==p["id"] for x in json.loads(mode_body))==(mode=="services")),"Product mode and substring search")
check(req(b,"/pos/booking-products?mode=invalid")[0]==400,"Invalid catalogue mode accepted")
s,_,body=req(b,"/pos/booking-products?categoryId="+str(p["categoryId"]))
category_products=json.loads(body)
check(s==200 and 0<len(category_products)<=36 and all(x["categoryId"]==p["categoryId"] for x in category_products),"POS category scoped page")
check(any(x["id"]==p["id"] for x in category_products),"Category excludes matching service")
s,_,body=req(b,"/pos/booking-products?categoryId="+str(p["categoryId"])+"&before="+str(category_products[-1]["id"]))
check(s==200 and all(x["id"]<category_products[-1]["id"] for x in json.loads(body)),"POS cursor pagination")
s,_,body=req(b,"/pos/booking-item?id="+str(p["id"]))
check(s==200,"Booking item");item=json.loads(body);m=item["fields"][0]["id"]
check(item["product"]["price"]==5.125,"Item must return discounted selling price")
line={"productId":p["id"],"quantity":6,"sizeId":None,"colourId":None,"quotedPrice":p["price"],"measurements":[{"id":m,"value":"100.25","method":2}]}
form={"requestKey":str(uuid.uuid4()),"customerId":customers[0]["id"],"payload":json.dumps([line,dict(line,measurements=[{"id":m,"value":"100.25","method":1}])]),"__RequestVerificationToken":token(page)}
path="/pos/book"
status,_,_=req(b,path,dict(form,payload=json.dumps([dict(line,measurements=[])])))
check(status==400,"Missing measurement must return 400; actual HTTP "+str(status))
check(req(b,path,dict(form,payload=json.dumps([dict(line,quotedPrice=1)])))[0]==400,"Tampered price accepted")
check(req(b,path,dict(form,payload=json.dumps([dict(line,quotedPrice=6.125)])))[0]==400,"Regular price accepted instead of active discount")
check(req(b,path,dict(form,payload=json.dumps([dict(line,measurements=[{"id":m,"value":"200"}])])))[0]==400,"Out of range accepted")
check(req(b,path,dict(form,payload=json.dumps([dict(line,measurements=[{"id":m,"value":"100.25","method":9}])])))[0]==400,"Invalid method accepted")
check(req(b,path,{"requestKey":form["requestKey"]})[0]==400,"Booking CSRF")
s,_,body=req(b,path,dict(form,preview="true"));check(s==200,"Delivery preview: "+body[:200]);preview=json.loads(body)
check(preview["id"]==0 and not preview["invoiceNumber"] and len(preview["lineDates"])==2 and preview["quote"],"Preview shape")
check(preview["subtotal"]==61.5 and preview["shippingCharge"]==0,"Preview amount breakdown")
check(all(x["tailorId"]>0 and x["tailorName"] for x in preview["lineDates"]),"Preview assigned tailor missing")
check(req(b,path,form)[0]==412,"Unconfirmed booking accepted")
check(req(b,path,dict(form,confirmedQuote="0"*64))[0]==412,"Invalid quote accepted")
s,_,body=req(b,path,dict(form,preview="true"));check(s==200 and json.loads(body)["quote"]==preview["quote"],"Preview changed capacity")
form["confirmedQuote"]=preview["quote"]
s,_,body=req(b,path,form);check(s==200,"Booking failed: "+body[:200]);order=json.loads(body)
check(order["deliveryDate"]==preview["deliveryDate"] and order["grandTotal"]==preview["grandTotal"],"Confirmed dates or total changed")
print("DELIVERY PREVIEW HTTP PASS: two item dates, no invoice on preview, repeatable quote, missing/invalid confirmation blocked.")
check(order["invoiceNumber"].startswith("IBD-S-") and order["grandTotal"]==61.5 and not order["replayed"],"Booking result")
s,_,body=req(b,path,form);check(s==200 and json.loads(body)["id"]==order["id"] and json.loads(body)["replayed"],"Replay duplicate")
check(req(b,path,dict(form,payload=json.dumps([line])))[0]==409,"Changed replay accepted")
check(req(browser(),"/pos")[0]==302,"Anonymous booking")
print("POS BOOKING HTTP PASS: actual two lines, customer, required measurements, server price, invoice, capacity date and idempotency.")
# After the real booking, day 4 has 30 reserved minutes and no free slot in the service category.
from datetime import datetime,timezone,timedelta
ownerjar=http.cookiejar.MozillaCookieJar(os.environ["IBDAA_BOOKING_COOKIE_FILE"]+".owner");ownerjar.load(ignore_discard=True,ignore_expires=True)
owner=urllib.request.build_opener(NoRedirect(),urllib.request.HTTPCookieProcessor(ownerjar),urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
day=(datetime.now(timezone.utc)+timedelta(hours=3,days=4)).date().isoformat()
capacity_path="/tailors?date="+day
s,_,markup=req(owner,capacity_path)
check(s==200,"Capacity dashboard")
row=re.search(r'<tr[^>]*data-capacity-category="'+str(p["categoryId"])+r'"[^>]*>',markup)
check(row is not None and 'data-capacity-total="30"' in row.group(0) and 'data-capacity-booked="30"' in row.group(0) and 'data-capacity-free="0"' in row.group(0) and 'data-category-booked="30"' in row.group(0),"Booked day capacity mismatch")
check(req(b,capacity_path)[0]==403,"Cashier capacity access")
print("CAPACITY HTTP PASS: real reserved date 30/30 minutes, zero available, permission isolation.")
# A booked tailor cannot be disabled or lose production rights while assigned work is unfinished.
assigned=preview["lineDates"][0]["tailorId"]
s,_,staff=req(owner,"/users?id="+str(assigned));check(s==200,"Assigned tailor staff page")
def staff_fields(markup,kind):
    m=re.search(r'<form[^>]*data-staff="'+kind+r'"[^>]*>(.*?)</form>',markup,re.S)
    check(m is not None,"Missing staff "+kind+" form")
    form=m.group(1)
    return {"id":str(assigned),"expectedVersion":re.search(r'name="expectedVersion" value="(\d+)"',form).group(1),"__RequestVerificationToken":token(form)}
s,_,reply=req(owner,"/users/status",dict(staff_fields(staff,"status"),active="false"))
check(s==409 and "unfinished orders" in reply,"Assigned tailor disable accepted")
s,_,reply=req(owner,"/users/permissions",dict(staff_fields(staff,"permissions"),permissions="8192"))
check(s==409 and "unfinished orders" in reply,"Assigned tailor production permission removed")
print("STAFF PRODUCTION GUARD PASS: real unfinished order blocks disabling and production permission removal.")

with open(os.environ["IBDAA_BOOKING_COOKIE_FILE"]+".invoice","w",encoding="ascii") as out: out.write(order["invoiceNumber"])
