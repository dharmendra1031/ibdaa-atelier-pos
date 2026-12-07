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
s,body=req(cashier,"/FreshAuth/Pos/Booking");parser=Fields();parser.feed(body)
s2,customer_body=req(cashier,"/FreshAuth/Pos/BookingCustomers?search=96598760001");check(s2==200,"Ready customer")
channel_form={"customerId":json.loads(customer_body)[0]["id"],"__RequestVerificationToken":parser.values["__RequestVerificationToken"],"fulfillment":"1"}
book_path="/FreshAuth/Pos/Book"

# Isolated synthetic ready-made product activated only after earlier catalogue tests.
import datetime
s,body=req(owner,"/FreshAuth/Purchases/Index");check(s==200,"Ready-made purchase screen")
supplier=re.search(r'<option value="(\d+)">CI-UI-SUP',body).group(1)
ready=re.search(r'<option value="(P:\d+)">CI-READY',body).group(1)
parser=Fields();parser.feed(re.search(r'<form[^>]*data-purchase="receive"[^>]*>(.*?)</form>',body,re.S).group(1));pf=parser.values
receipt={"key":pf["key"],"__RequestVerificationToken":pf["__RequestVerificationToken"],"supplier":supplier,"invoice":"CI-READY-RECEIPT","date":(datetime.datetime.now(datetime.timezone.utc)+datetime.timedelta(hours=3)).date().isoformat(),"confirmed":"true","lines[0].Item":ready,"lines[0].Quantity":"3","lines[0].PurchaseAmount":"9.000"}
check(req(owner,"/FreshAuth/Purchases/Receive",receipt)[0]==302,"Ready-made receipt")
s,body=req(cashier,"/FreshAuth/Pos/BookingProducts?search=CI-READY");rp=json.loads(body)[0]
ready_line={"productId":rp["id"],"quantity":2,"sizeId":None,"colourId":None,"quotedPrice":rp["price"],"measurements":[]}
def confirm_quote(b,form):
    status,markup=req(b,book_path,dict(form,preview="true"))
    check(status==200,"Delivery preview failed: "+markup[:200])
    form["confirmedQuote"]=json.loads(markup)["quote"]
    return form
ready_form=dict(channel_form,requestKey=str(uuid.uuid4()),channel="1",notes="",payload=json.dumps([ready_line]))
s,body=req(cashier,"/FreshAuth/Pos/BookingItem?id="+str(rp["id"]));stock=json.loads(body)
check(s==200 and stock["readyStock"]==3 and stock["readyStockConfigured"],"Ready-made stock readback")
check(req(cashier,book_path,dict(ready_form,preview="true",payload=json.dumps([dict(ready_line,quantity=4)])))[0]==400,"Oversell preview accepted")
check(req(cashier,book_path,dict(ready_form,preview="true",payload=json.dumps([ready_line,ready_line])))[0]==400,"Duplicate cart lines oversell preview accepted")
confirm_quote(cashier,ready_form)
s,body=req(cashier,book_path,ready_form);check(s==200,"Ready-made sale "+str(s)+" "+body[:160]);ready_order=json.loads(body)
s,body=req(cashier,book_path,ready_form);check(s==200 and json.loads(body)["replayed"],"Ready-made replay")
check(req(cashier,book_path,dict(ready_form,requestKey=str(uuid.uuid4()),preview="true"))[0]==400,"Remaining stock preview guard")
check(req(cashier,book_path,dict(ready_form,requestKey=str(uuid.uuid4())))[0]==400,"Ready-made remaining stock commit guard")
s,body=req(cashier,"/FreshAuth/Pos/BookingItem?id="+str(rp["id"]));check(s==200 and json.loads(body)["readyStock"]==1,"Ready-made stock after sale")
s,body=req(cashier,"/FreshAuth/Pos/Payment?invoice="+ready_order["invoiceNumber"]);check(s==200 and 'data-order-ready="true"' in body,"Ready-made no tailor required")
s,body=req(owner,"/FreshAuth/Inventory/Index");check(s==200 and 'data-stock-code="CI-READY" data-stock-balance="1.000"' in body,"Ready-made balance")
print("READY-MADE HTTP PASS: received 3, sold 2 once, oversell rollback, no tailor, one left.")

# Real alert configuration and dashboard readback; after earlier audit assertions.
s,body=req(owner,"/FreshAuth/Products/DeliverySettings")
check(s==200 and 'data-alert-settings="true"' in body,"Alert settings page")
alert_form=re.search(r'<form[^>]*data-alert-settings="true"[^>]*>(.*?)</form>',body,re.S).group(1)
parser=Fields();parser.feed(alert_form)
alert_data={"expected":parser.values["expected"],"alertDays":"5","__RequestVerificationToken":parser.values["__RequestVerificationToken"]}
alert_path="/FreshAuth/Products/SaveDeliveryAlerts"
check(req(owner,alert_path,dict(alert_data,alertDays="31"))[0]==400,"Invalid alert horizon")
check(req(owner,alert_path,alert_data)[0]==302,"Save alert horizon")
check(req(owner,alert_path,alert_data)[0]==409,"Stale alert setting")
s,body=req(owner,"/FreshAuth/Products/DeliverySettings")
check(s==200 and re.search(r'name="alertDays"[^>]*value="5"',body) is not None,"Saved alert days")
s,body=req(owner,"/FreshAuth/Products/ShopSetup")
check(s==200 and 'data-guided-setup=' not in body and 'data-setup="confirm"' not in body and 'data-terminal-ready="true"' in body,"Setup readiness")
for who in (owner,cashier):
    s,body=req(who,"/FreshAuth/Workspace")
    check(s==200 and 'data-alert-window="5"' in body,"Configured alert horizon not applied")
print("DELIVERY ALERT SETTINGS PASS: range, saved configuration, stale write, live scoped dashboard and shop readiness.")

# Test actual dashboard after the ready-made sale, not just empty fixture markup.
for b in (owner,cashier):
    s,body=req(b,"/FreshAuth/Workspace")
    check(s==200 and 'data-dashboard-invoice="'+ready_order["invoiceNumber"]+'"' in body,"Recent order dashboard")
    check(re.search(r'data-kpi="open-orders">[1-9][0-9]*</strong>',body) is not None,"Live open orders")
    check('data-kpi="collection"' in body and 'data-kpi="outstanding"' in body,"Financial KPIs")
    check('data-delivery-alerts="true"' in body and 'data-kpi="approaching"' in body and 'data-kpi="overdue"' in body,"Scoped delivery alerts")
tailor=client(".tailor")
s,body=req(tailor,"/FreshAuth/Workspace")
check(s==200 and 'data-dashboard-tailor="true"' in body and 'data-kpi="assigned"' in body,"Tailor workload")
check('data-dashboard-invoice=' not in body and 'data-kpi="collection"' not in body and 'data-kpi="outstanding"' not in body,"Tailor dashboard financial isolation")
check('data-new-job-alert="true"' in body and re.search(r'data-kpi="new-jobs">[1-9][0-9]*</strong>',body) is not None,"New assigned jobs alert")
check('data-delivery-alerts=' not in body,"Tailor sees shop-wide delivery alerts")
print("DASHBOARD HTTP PASS: real orders, scoped financial totals, new assigned jobs and delivery alerts; isolated tailor workload.")

# Actual invoice, date filtering and role isolation.
for b in (owner,cashier):
    s,body=req(b,"/FreshAuth/Pos/Orders?"+urllib.parse.urlencode({"search":ready_order["invoiceNumber"]}))
    check(s==200 and 'data-register-invoice="'+ready_order["invoiceNumber"]+'"' in body,"Order register invoice search (HTTP "+str(s)+")")
    s,body=req(b,"/FreshAuth/Pos/Orders?search=CI-NO-ORDER-ABC")
    check(s==200 and 'data-register-empty="true"' in body,"Order register empty state")
    s,body=req(b,"/FreshAuth/Pos/Orders?from=2000-01-01&to=2000-01-02")
    check(s==200 and 'data-register-empty="true"' in body,"Date range search")
# Full-permission Owner can open order and payment operations without using a Cashier login.
check(req(owner,"/FreshAuth/Pos/Payment?invoice="+ready_order["invoiceNumber"])[0]==200,"Owner payment screen denied")
s,body=req(owner,"/FreshAuth/Pos/Orders?search="+ready_order["invoiceNumber"])
check(s==200 and '/FreshAuth/Pos/Payment?invoice=' in body,"Owner register action missing")
check(req(tailor,"/FreshAuth/Pos/Orders")[0]==403,"Tailor order register denied")
print("ORDER REGISTER HTTP PASS: actual invoice, date and empty filters, owner/cashier scope, tailor denial.")

# Material reporting reconciles the already posted lot ledger, not planned usage.
report="/FreshAuth/Inventory/Usage?code=CI-UI-MAT"
s,body=req(owner,report)
check(s==200 and 'data-usage-code="CI-UI-MAT" data-consumed="2.500" data-returned="0.500" data-net="2.000" data-balance="15.249"' in body,"Material usage reconciliation")
check('data-usage-movement="5"' in body and 'data-usage-movement="6"' in body and '/FreshAuth/JobCards/Card?id=' in body,"Order-linked movements")
check('data-usage-code="CI-AQAD"' not in body and 'Customer linen' not in body,"Material filter/customer fabric")
s,body=req(owner,report+"&from=2000-01-01&to=2000-01-02")
check(s==200 and 'data-usage-code="CI-UI-MAT" data-consumed="0.000" data-returned="0.000" data-net="0.000" data-balance="15.249"' in body and 'data-usage-empty="true"' in body,"Period filter and current balance")
check(req(owner,report+"&from=2020-01-02&to=2020-01-01")[0]==400,"Invalid date range")
check(req(cashier,report)[0]==403 and req(tailor,report)[0]==403,"Owner-only material report")
print("MATERIAL USAGE REPORT PASS: gross/return/net/stock, order linkage, date and material filters, permission isolation.")
