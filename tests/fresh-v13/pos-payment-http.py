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
invoice=os.environ["IBDAA_TEST_INVOICE"]
path="/payments?invoice="+urllib.parse.quote(invoice)
s,_,page=req(b,path);check(s==200 and "61.500" in page,"Unpaid invoice view")
import re
oid=re.search(r'name="orderId" value="(\d+)"',page).group(1)
form={"requestKey":str(uuid.uuid4()),"orderId":oid,"amount":"20.000","method":"1","tendered":"25.000","__RequestVerificationToken":token(page)}
post="/payments/collect"
check(req(b,post,dict(form,amount="62.000",tendered="62.000"))[0]==400,"Overpayment accepted")
check(req(b,post,dict(form,tendered="19.000"))[0]==400,"Insufficient tender accepted")
check(req(b,post,{"orderId":oid})[0]==400,"CSRF accepted")
check(req(b,post,form)[0]==400,"Cash payment without register accepted")
register="/cash-register"
change="/cash-register/change"
s,_,reg=req(b,register);check(s==200 and "Open register" in reg,"Register opening page")
opening={"requestKey":str(uuid.uuid4()),"operation":"1","cash":"10.000","__RequestVerificationToken":token(reg)}
check(req(b,change,dict(opening,cash="-1"))[0]==400,"Negative opening accepted")
check(req(b,change,{"operation":"1","cash":"10"})[0]==400,"Register CSRF accepted")
check(req(b,change,opening)[0]==302,"Actual register opening failed")
check(req(b,change,opening)[0]==302,"Opening replay failed")
check(req(b,change,dict(opening,requestKey=str(uuid.uuid4())))[0]==409,"Duplicate open accepted")
s,_,reg=req(b,register);check(s==200 and "Register open" in reg and 'data-expected="10.000"' in reg,"Opening balance")
sid=re.search(r'data-register-id="(\d+)"',reg).group(1)
ownerjar=http.cookiejar.MozillaCookieJar(os.environ["IBDAA_BOOKING_COOKIE_FILE"]+".owner");ownerjar.load(ignore_discard=True,ignore_expires=True)
owner=urllib.request.build_opener(NoRedirect(),urllib.request.HTTPCookieProcessor(ownerjar),urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
s,_,staff=req(owner,"/users");check(s==200,"Owner staff lookup")
row=re.search(r'<tr data-user="ci-auth-cashier">.*?</tr>',staff,re.S)
check(row is not None,"Cashier staff row missing")
detail=html.unescape(re.search(r'href="([^"]+)"',row.group(0)).group(1))
s,_,staff=req(owner,detail);check(s==200,"Cashier detail")
def staff_fields(kind):
    m=re.search(r'<form[^>]*data-staff="'+kind+r'"[^>]*>(.*?)</form>',staff,re.S)
    check(m is not None,"Missing staff "+kind+" form")
    markup=m.group(1)
    return {k:re.search(r'name="'+k+r'" value="(\d+)"',markup).group(1) for k in ("id","expectedVersion")} | {"__RequestVerificationToken":token(markup)}
s,_,reply=req(owner,"/users/status",dict(staff_fields("status"),active="false"))
check(s==409 and "open cash register" in reply,"Open-register cashier disabled")
s,_,reply=req(owner,"/users/permissions",dict(staff_fields("permissions"),permissions="8"))
check(s==409 and "open cash register" in reply,"Open-register cashier permission removed")
print("STAFF REGISTER GUARD PASS: open register prevents disabling or removing register access.")
s,_,body=req(b,post,form);check(s==200,"Cash collection failed: "+body[:200]);cash=json.loads(body)
check(cash["received"]==20 and cash["outstanding"]==41.5 and not cash["replayed"],"Cash result")
s,_,body=req(b,post,form);check(s==200 and json.loads(body)["transactionId"]==cash["transactionId"] and json.loads(body)["replayed"],"Duplicate cash")
check(req(b,post,dict(form,amount="21.000"))[0]==409,"Changed replay accepted")
knet=dict(form,requestKey=str(uuid.uuid4()),method="2",amount="30.000",tendered="",reference="CI-KNET-001")
s,_,body=req(b,post,knet);check(s==200 and json.loads(body)["outstanding"]==11.5,"KNET collection")
check(req(b,post,dict(knet,requestKey=str(uuid.uuid4()),amount="1.000"))[0]==409,"Duplicate external reference")
card=dict(knet,requestKey=str(uuid.uuid4()),method="3",amount="11.500",reference="CI-CARD-001")
s,_,body=req(b,post,card);check(s==200 and json.loads(body)["outstanding"]==0,"Card settlement")
check(req(b,post,dict(card,requestKey=str(uuid.uuid4()),amount="0.001",reference="CI-CARD-002"))[0]==400,"Paid invoice overpayment")
check("Paid in full" in req(b,path)[2],"Paid status missing")
check(req(browser(),path)[0]==302,"Anonymous payment lookup")
print("PAYMENT HTTP PASS: advance cash, KNET and card balance, overpayment, duplicate key/reference and CSRF rejection.")

s,_,reg=req(b,register);check(s==200 and 'data-expected="30.000"' in reg,"Cash register includes noncash or tender change")
closing={"requestKey":str(uuid.uuid4()),"operation":"2","sessionId":sid,"cash":"29.500","__RequestVerificationToken":token(reg)}
check(req(b,change,dict(closing,sessionId="2147483647"))[0]==409,"Foreign register closing accepted")
check(req(b,change,closing)[0]==302,"Actual register closing failed")
check(req(b,change,closing)[0]==302,"Closing replay failed")
check(req(b,change,dict(closing,cash="30.000"))[0]==409,"Modified closing replay accepted")
s,_,reg=req(b,register);check(s==200 and "Register closed" in reg and 'data-difference="-0.500"' in reg,"Closing shortage missing")
check(req(browser(),register)[0]==302,"Anonymous register access")
print("REGISTER HTTP PASS: actual opening, cash without register denied, idempotent open/close, duplicate and foreign session denials, 0.500 shortage.")
