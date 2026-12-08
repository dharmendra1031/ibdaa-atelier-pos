# Isolated test; reuse accepted fixture helpers without executing the receipt test again.
import http.cookiejar
import os
import re
import ssl
import urllib.error
import urllib.parse
import urllib.request
from html.parser import HTMLParser
BASE="https://127.0.0.1:5443"
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self,req,fp,code,msg,headers,newurl): return None
def client(suffix):
    jar=http.cookiejar.MozillaCookieJar(os.environ["IBDAA_BOOKING_COOKIE_FILE"]+suffix)
    jar.load(ignore_discard=True,ignore_expires=True)
    return urllib.request.build_opener(NoRedirect(),urllib.request.HTTPCookieProcessor(jar),urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
def req(b,path,data=None):
    try: r=b.open(BASE+path,data=urllib.parse.urlencode(data).encode() if data is not None else None,timeout=30)
    except urllib.error.HTTPError as e: r=e
    with r: return r.code,r.read().decode("utf-8",errors="replace")
def check(ok,msg):
    if not ok: raise RuntimeError(msg)
class Fields(HTMLParser):
    def __init__(self): super().__init__();self.values={}
    def handle_starttag(self,tag,attrs):
        a=dict(attrs)
        if tag=="input" and a.get("name"): self.values[a["name"]]=a.get("value","")
def form(page,code):
    p=Fields();p.feed(re.search(r'<form[^>]*data-map="'+code+r'"[^>]*>(.*?)</form>',page,re.S).group(1));return p.values

import json,uuid
owner=client(".owner");cashier=client("")
s,body=req(cashier,"/pos");parser=Fields();parser.feed(body)
s2,customer_body=req(cashier,"/pos/booking-customers?search=96598760001");check(s2==200,"Ready customer")
channel_form={"customerId":json.loads(customer_body)[0]["id"],"__RequestVerificationToken":parser.values["__RequestVerificationToken"],"fulfillment":"1"}
book_path="/pos/book"

# Isolated synthetic ready-made product activated only after earlier catalogue tests.
s,body=req(cashier,"/pos/booking-products?search=CI-READY");rp=json.loads(body)[0]
ready_line={"productId":rp["id"],"quantity":2,"sizeId":None,"colourId":None,"quotedPrice":rp["price"],"measurements":[]}
def confirm_quote(b,form):
    status,markup=req(b,book_path,dict(form,preview="true"))
    check(status==200,"Delivery preview failed: "+markup[:200])
    form["confirmedQuote"]=json.loads(markup)["quote"]
    return form
ready_form=dict(channel_form,requestKey=str(uuid.uuid4()),channel="1",notes="",payload=json.dumps([ready_line]))
s,body=req(cashier,"/pos/booking-item?id="+str(rp["id"]));check(s==200 and "readyStock" not in json.loads(body),"Inventory field still exposed")
check(req(cashier,book_path,dict(ready_form,preview="true",payload=json.dumps([dict(ready_line,quantity=4)])))[0]==200,"Ready-made preview without purchase")
confirm_quote(cashier,ready_form)
s,body=req(cashier,book_path,ready_form);check(s==200,"Ready-made sale "+str(s)+" "+body[:160]);ready_order=json.loads(body)
s,body=req(cashier,book_path,ready_form);check(s==200 and json.loads(body)["replayed"],"Ready-made replay")
s,body=req(cashier,"/payments?invoice="+ready_order["invoiceNumber"]);check(s==200 and 'data-order-ready="true"' in body,"Ready-made no tailor required")
print("READY-MADE HTTP PASS: direct sale, replay safety and no tailor without inventory.")

# Real alert configuration and dashboard readback; after earlier audit assertions.
s,body=req(owner,"/settings/delivery")
check(s==200 and 'data-alert-settings="true"' in body,"Alert settings page")
alert_form=re.search(r'<form[^>]*data-alert-settings="true"[^>]*>(.*?)</form>',body,re.S).group(1)
parser=Fields();parser.feed(alert_form)
alert_data={"expected":parser.values["expected"],"alertDays":"5","__RequestVerificationToken":parser.values["__RequestVerificationToken"]}
alert_path="/settings/delivery-alerts"
check(req(owner,alert_path,dict(alert_data,alertDays="31"))[0]==400,"Invalid alert horizon")
check(req(owner,alert_path,alert_data)[0]==302,"Save alert horizon")
check(req(owner,alert_path,alert_data)[0]==409,"Stale alert setting")
s,body=req(owner,"/settings/delivery")
check(s==200 and re.search(r'name="alertDays"[^>]*value="5"',body) is not None,"Saved alert days")
s,body=req(owner,"/settings")
check(s==200 and 'data-guided-setup=' not in body and 'data-setup="confirm"' not in body and 'data-terminal-ready=' not in body,"Setup readiness")
for who in (owner,cashier):
    s,body=req(who,"/dashboard")
    check(s==200 and 'data-alert-window="5"' in body,"Configured alert horizon not applied")
print("DELIVERY ALERT SETTINGS PASS: range, saved configuration, stale write, live scoped dashboard and shop readiness.")

# Test actual dashboard after the ready-made sale, not just empty fixture markup.
for b in (owner,cashier):
    s,body=req(b,"/dashboard")
    check(s==200 and 'data-dashboard-invoice="'+ready_order["invoiceNumber"]+'"' in body,"Recent order dashboard")
    check(re.search(r'data-kpi="open-orders">[1-9][0-9]*</strong>',body) is not None,"Live open orders")
    check('data-kpi="collection"' in body and 'data-kpi="outstanding"' in body,"Financial KPIs")
    check('data-delivery-alerts="true"' in body and 'data-kpi="approaching"' in body and 'data-kpi="overdue"' in body,"Scoped delivery alerts")
tailor=client(".tailor")
s,body=req(tailor,"/dashboard")
check(s==200 and 'data-dashboard-tailor="true"' in body and 'data-kpi="assigned"' in body,"Tailor workload")
check('data-dashboard-invoice=' not in body and 'data-kpi="collection"' not in body and 'data-kpi="outstanding"' not in body,"Tailor dashboard financial isolation")
check('data-new-job-alert="true"' in body and re.search(r'data-kpi="new-jobs">[1-9][0-9]*</strong>',body) is not None,"New assigned jobs alert")
check('data-delivery-alerts=' not in body,"Tailor sees shop-wide delivery alerts")
print("DASHBOARD HTTP PASS: real orders, scoped financial totals, new assigned jobs and delivery alerts; isolated tailor workload.")

# Actual invoice, date filtering and role isolation.
for b in (owner,cashier):
    s,body=req(b,"/orders?"+urllib.parse.urlencode({"search":ready_order["invoiceNumber"]}))
    check(s==200 and 'data-register-invoice="'+ready_order["invoiceNumber"]+'"' in body,"Order register invoice search (HTTP "+str(s)+")")
    s,body=req(b,"/orders?search=CI-NO-ORDER-ABC")
    check(s==200 and 'data-register-empty="true"' in body,"Order register empty state")
    s,body=req(b,"/orders?from=2000-01-01&to=2000-01-02")
    check(s==200 and 'data-register-empty="true"' in body,"Date range search")
# Full-permission Owner can open order and payment operations without using a Cashier login.
check(req(owner,"/payments?invoice="+ready_order["invoiceNumber"])[0]==200,"Owner payment screen denied")
s,body=req(owner,"/orders?search="+ready_order["invoiceNumber"])
check(s==200 and '/payments?invoice=' in body,"Owner register action missing")
check(req(tailor,"/orders")[0]==403,"Tailor order register denied")
print("ORDER REGISTER HTTP PASS: actual invoice, date and empty filters, owner/cashier scope, tailor denial.")

# Material endpoints are no longer application features.
for path in ("/materials","/suppliers","/purchases","/inventory","/product-materials","/inventory/usage","/pos/booking-materials?id=1"):
    check(req(owner,path)[0]==404,"Retired endpoint still reachable: "+path)
bad=dict(ready_form,requestKey=str(uuid.uuid4()),preview="true",payload=json.dumps([dict(ready_line,materials=[{"materialId":1,"quantity":1}])]))
check(req(cashier,book_path,bad)[0]==400,"Removed material payload accepted")
print("RETIRED MATERIAL ROUTES PASS")

# Complete the actual ready-made lifecycle before backup, without any stock fixture.
status,markup=req(cashier,"/payments?invoice="+ready_order["invoiceNumber"])
check(status==200,"Ready-made payment page")
fields=Fields();fields.feed(markup)
payment={"requestKey":str(uuid.uuid4()),"orderId":fields.values["orderId"],
         "amount":fields.values["amount"],"method":"2","reference":"CI-READY-"+uuid.uuid4().hex,
         "__RequestVerificationToken":fields.values["__RequestVerificationToken"]}
check(req(cashier,"/pos/handover",dict(payment,confirmed="true"))[0]==409,"Unpaid handover accepted")
status,result=req(cashier,"/payments/collect",payment)
check(status==200 and json.loads(result)["outstanding"]==0,"Ready-made balance payment: "+result[:200])
status,markup=req(cashier,"/payments?invoice="+ready_order["invoiceNumber"])
check(status==200 and 'data-handover="true"' in markup,"Paid ready-made handover unavailable")
fields=Fields();fields.feed(markup)
status,result=req(cashier,"/pos/handover",{"orderId":fields.values["orderId"],"confirmed":"true","__RequestVerificationToken":fields.values["__RequestVerificationToken"]})
check(status==302,"Ready-made handover failed: "+result[:200])
status,markup=req(cashier,"/payments?invoice="+ready_order["invoiceNumber"])
check(status==200 and 'data-order-status="6"' in markup,"Delivered order not persisted")
print("READY-MADE DELIVERY PASS: unpaid handover denied, full payment and actual handover recorded.")
