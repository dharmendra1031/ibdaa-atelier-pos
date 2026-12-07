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
owner=client(".owner");admin=client(".admin")
path="/FreshAuth/ProductMaterials/Index";save="/FreshAuth/ProductMaterials/Save"
s,body=req(owner,path)
check(s==200 and "CI-MADE" in body and "CI-SERVICE" in body and 'data-product="CI-READY"' not in body,"Tailoring product list")
product=re.search(r'<option[^>]*value="(\d+)"[^>]*data-product="CI-MADE"',body).group(1)
s,body=req(owner,path+"?product="+product);check(s==200,"Material selection")
fabric=form(body,"CI-UI-MAT");aqad=form(body,"CI-AQAD")
bad=dict(aqad,qty="1.500",active="true")
check(req(owner,save,bad)[0]==400,"Fractional piece suggestion accepted")
data=dict(fabric,qty="2.125",active="true")
check(req(owner,save,data)[0]==302,"Create mapping")
check(req(owner,save,data)[0]==409,"Duplicate stale insert")
s,body=req(owner,path+"?product="+product);check(s==200,"Mapping reload")
current=form(body,"CI-UI-MAT");check(current["qty"]=="2.125" and len(current["expected"])==16,"Mapping readback")
edit=dict(current,qty="2.500",active="true")
check(req(owner,save,edit)[0]==302,"Edit mapping")
check(req(owner,save,edit)[0]==409,"Stale edit")
s,body=req(owner,path+"?product="+product);current=form(body,"CI-UI-MAT")
check(req(owner,save,dict(current,active="false"))[0]==302,"Disable mapping")
check(req(admin,path)[0]==403,"Unauthorized mapping")
check(req(owner,save,{"product":product})[0]==400,"Missing CSRF")
print("PRODUCT MATERIAL HTTP PASS: per-garment suggestion, unit validation, stale edit, disable and permissions.")

# Active service suggestion, without stock writes.
import json
service=re.search(r'<option[^>]*value="(\d+)"[^>]*data-product="CI-SERVICE"',req(owner,path)[1]).group(1)
s,body=req(owner,path+"?product="+service);check(s==200,"Service mapping")
row=form(body,"CI-UI-MAT")
check(req(owner,save,dict(row,qty="2.125",active="true"))[0]==302,"Active service mapping")
endpoint="/FreshAuth/Pos/BookingMaterials?id="
cashier=client("")
s,body=req(cashier,endpoint+service);check(s==200,"POS material suggestions status "+str(s))
rows=json.loads(body);fabric_row=next(r for r in rows if r['code']=='CI-UI-MAT');check(fabric_row['quantityPerPiece']==2.125 and fabric_row['available']==17.249 and any(r['code']=='CI-AQAD' and r['quantityPerPiece']==0 for r in rows),'POS material quantities and extras')
check(set(fabric_row)=={"id","code","name","nameAr","colour","colourAr","unit","quantityPerPiece","available"},"Cost or unexpected fields exposed")
check(req(cashier,endpoint+product)[0]==400,"Inactive product suggestions accepted")
check(req(cashier,endpoint+"-1")[0]==400,"Invalid POS product")
check(req(cashier,"/FreshAuth/Pos/Booking")[0]==200,"Booking page")
print("POS MATERIAL HTTP PASS: active suggestions, exact stock, no costs and inactive product rejection.")

import uuid
s,body=req(cashier,"/FreshAuth/Pos/Booking");check(s==200,"Booking form")
parser=Fields();parser.feed(body);csrf=parser.values["__RequestVerificationToken"]
s,body=req(cashier,"/FreshAuth/Pos/BookingCustomers?search=96598760001");check(s==200,"Customer");customer=json.loads(body)[0]["id"]
s,body=req(cashier,"/FreshAuth/Pos/BookingItem?id="+service);check(s==200,"Item");item=json.loads(body)
extra=next(r for r in rows if r["code"]=="CI-AQAD")
line={"productId":int(service),"quantity":1,"sizeId":None,"colourId":None,"quotedPrice":item["product"]["price"],"measurements":[{"id":item["fields"][0]["id"],"value":"100.25"}],"materials":[{"materialId":fabric_row["id"],"customerFabric":None,"quantity":2.375},{"materialId":extra["id"],"customerFabric":None,"quantity":2},{"materialId":None,"customerFabric":"Customer linen","quantity":3.25}]}
book={"requestKey":str(uuid.uuid4()),"customerId":customer,"payload":json.dumps([line]),"__RequestVerificationToken":csrf}
def confirm_quote(b,form):
    status,markup=req(b,"/FreshAuth/Pos/Book",dict(form,preview="true"))
    check(status==200,"Delivery preview failed: "+markup[:200])
    form["confirmedQuote"]=json.loads(markup)["quote"]
    return form
bad=dict(line,materials=[dict(line["materials"][1],quantity=1.5)])
check(req(cashier,"/FreshAuth/Pos/Book",confirm_quote(cashier,dict(book,payload=json.dumps([bad]))))[0]==400,"Fractional accessory accepted")
confirm_quote(cashier,book)
s,body=req(cashier,"/FreshAuth/Pos/Book",book);check(s==200,"Material booking status "+str(s));order=json.loads(body)
s,body=req(cashier,"/FreshAuth/Pos/Book",book);check(s==200 and json.loads(body)["id"]==order["id"] and json.loads(body)["replayed"],"Material booking replay")
print("ORDER MATERIAL PLAN HTTP PASS: modified fabric, extra accessory, customer fabric and booking replay.")

# Actual material order must be visible to the assigned tailor without cost fields.
job="/FreshAuth/JobCards/Index"
tailor=client(".tailor")
s,body=req(tailor,job);check(s==200,"Assigned jobs")
match=re.search(r'data-job-invoice="'+re.escape(order["invoiceNumber"])+r'" data-job-id="(\d+)"',body)
check(match is not None,"New job missing from assigned tailor dashboard")
new_row=re.search(r'<tr[^>]*data-job-id="'+match.group(1)+r'"[^>]*>(.*?)</tr>',body,re.S)
check(new_row is not None and 'data-new-assignment="true"' in new_row.group(1),"New assignment marker missing")
def new_job_count():
    s,markup=req(tailor,"/FreshAuth/Workspace")
    count=re.search(r'data-kpi="new-jobs">(\d+)</strong>',markup)
    check(s==200 and count is not None and 'data-new-job-alert="true"' in markup,"Tailor notification count missing")
    check('data-kpi="collection"' not in markup and 'data-delivery-alerts=' not in markup,"Tailor alert leaked shop data")
    return int(count.group(1))
before_receipt=new_job_count()
check(before_receipt>0,"Assigned job not counted")
card="/FreshAuth/JobCards/Card?id="+match.group(1)
s,body=req(tailor,card);check(s==200 and 'data-job-material="CI-UI-MAT"' in body and 'data-job-material="CI-AQAD"' in body and 'data-job-material="customer"' in body and "Customer linen" in body and "2.375" in body and "100.25" in body,"Job card snapshot")
card_body=re.search(r'<section[^>]*data-job-card="[^"]+"[^>]*>(.*?)</section>',body,re.S).group(1)
check("96598760001" not in body and "KWD" not in card_body and "UnitPrice" not in card_body and "CI Edited Customer" in card_body,"Job card contact, customer or financial projection")
check('/FreshAuth/SetLanguage' in body and '/FreshAuth/Logout' in body,"Fresh route isolation")
check(req(tailor,"/FreshAuth/JobCards/Card?id=9223372036854775807")[0]==404,"Unknown job access")
check(req(cashier,card)[0]==200,"Booking cashier job card permission")
check(req(admin,card)[0]==403,"Admin without order permission")
s,body=req(owner,card);check(s==200,"Owner oversight")
print("JOB CARD HTTP PASS: assigned tailor list, measurements, materials, owner oversight and restricted access.")

s,body=req(tailor,card)
def production(page):
    parser=Fields();parser.feed(re.search(r'<form[^>]*data-production-update="true"[^>]*>(.*?)</form>',page,re.S).group(1));return parser.values
change=production(body);update="/FreshAuth/JobCards/Update"
check(change["next"]=="2","Initial production status")
check(req(tailor,update,dict(change,next="4"))[0]==409,"Skipped production stage")
check(req(tailor,update,dict(change,id="9223372036854775807"))[0]==404,"Foreign job update")
check(req(tailor,update,{"id":change["id"],"next":"2"})[0]==400,"Missing CSRF")
check(req(tailor,update,change)[0]==302,"Receive job")
check(req(tailor,update,change)[0]==302,"Status replay")
check(new_job_count()==before_receipt-1,"New assignment count did not decrement exactly once")
s,markup=req(tailor,job)
received_row=re.search(r'<tr[^>]*data-job-id="'+match.group(1)+r'"[^>]*>(.*?)</tr>',markup,re.S)
check(s==200 and received_row is not None and 'data-production-status="2"' in received_row.group(1) and 'data-new-assignment=' not in received_row.group(1),"Received job still marked new")
print("TAILOR ALERT ACKNOWLEDGEMENT PASS: assigned item indicator, counter decrement, idempotent receipt and scope isolation.")
s,body=req(tailor,card);change2=production(body)
check('data-production-status="2"' in body and change2["next"]=="3","Received readback")
check(req(tailor,update,dict(change2,expected=change["expected"]))[0]==409,"Stale job version")
check(req(tailor,update,change2)[0]==302,"Start tailoring")
s,body=req(tailor,card);change3=production(body)
check('data-production-status="3"' in body and change3["next"]=="4","Tailoring readback")
check(req(tailor,update,change3)[0]==302,"Ready for QC")
s,body=req(tailor,card)
check(s==200 and 'data-production-status="4"' in body and 'data-production-update="true"' not in body,"QC handoff")
check(req(tailor,update,dict(change3,next="5"))[0]==400,"Tailor QC bypass")
print("TAILOR STATUS HTTP PASS: received, tailoring, ready for QC, replay, stale, stage skip and CSRF guards.")

# QC and alteration must not create financial refunds or new orders.
qc="/FreshAuth/JobCards/QualityCheck"
s,body=req(cashier,card);check(s==200,"Cashier QC card")
def qc_fields(page):
    parser=Fields();parser.feed(re.search(r'<form[^>]*data-qc="true"[^>]*>(.*?)</form>',page,re.S).group(1));return parser.values
decision=qc_fields(body)
check(req(tailor,qc,dict(decision,**{"pass":"true","__RequestVerificationToken":change3["__RequestVerificationToken"]}))[0]==403,"Tailor QC permission")
check(req(cashier,qc,dict(decision,**{"pass":"false","reason":""}))[0]==400,"Missing alteration reason")
check(req(cashier,qc,dict(decision,**{"pass":"true","reason":"Checked"}))[0]==302,"Pass QC")
check(req(cashier,qc,dict(decision,**{"pass":"true","reason":"Checked"}))[0]==409,"Stale QC replay")
s,body=req(cashier,card);check('data-production-status="5"' in body,"Ready status")
return_fields=qc_fields(body)
check(req(cashier,qc,dict(return_fields,**{"pass":"false","reason":"Adjust sleeve"}))[0]==302,"Return for alteration")
s,body=req(tailor,card);check('data-production-status="3"' in body,"Alteration returned to tailor")
again=production(body);check(req(tailor,update,again)[0]==302,"Alteration ready for QC")
s,body=req(cashier,card);final_qc=qc_fields(body)
check(req(cashier,qc,dict(final_qc,**{"pass":"true","reason":"Rechecked"}))[0]==302,"Final QC")
s,body=req(cashier,card);check('data-production-status="5"' in body,"Final ready status")
print("QC HTTP PASS: cashier approval, alteration, tailor rework, stale and permission checks.")

# Owner explicitly posts actual usage against a matching received lot.
consume="/FreshAuth/JobCards/Consume"
def usage(page,code):
    markup=re.search(r'<form[^>]*data-consume="'+re.escape(code)+r'"[^>]*>(.*?)</form>',page,re.S).group(1)
    parser=Fields();parser.feed(markup)
    fields=parser.values
    fields["lot"]=re.search(r'<option value="(\d+)"',markup).group(1)
    return fields
s,body=req(owner,card);check(s==200,"Owner consumption form")
fabric=usage(body,"CI-UI-MAT");aqad=usage(body,"CI-AQAD")
post=dict(fabric,quantity="2.500",reason="Actual cutting",confirmed="true")
check(req(owner,consume,dict(post,confirmed="false"))[0]==400,"Unconfirmed consumption")
check(req(owner,consume,dict(post,lot=aqad["lot"]))[0]==400,"Wrong material lot")
check(req(owner,consume,dict(post,quantity="100000"))[0]==409,"Oversell consumption")
check(req(tailor,consume,dict(post,__RequestVerificationToken=change3["__RequestVerificationToken"]))[0]==403,"Tailor stock posting denied")
check(req(owner,consume,post)[0]==302,"Post fabric usage")
check(req(owner,consume,post)[0]==302,"Consumption replay")
check(req(owner,consume,dict(post,quantity="2.501"))[0]==409,"Conflicting usage replay")
check(req(owner,consume,dict(aqad,quantity="1.5",reason="Buttons",confirmed="true"))[0]==400,"Fractional button usage")
check(req(owner,consume,dict(aqad,quantity="2",reason="Buttons",confirmed="true"))[0]==302,"Post accessory usage")
s,body=req(tailor,card)
# Razor may HTML-encode the dash; assert decoded cell text rather than raw HTML.
from html import unescape
actual={code:unescape(value).strip() for code,value in re.findall(r'<td[^>]*data-actual="([^"]+)"[^>]*>([^<]*)</td>',body)}
check(s==200 and actual.get("CI-UI-MAT")=="2.500" and actual.get("CI-AQAD")=="2.000" and actual.get("customer")=="—" and 'data-consume=' not in body,"Actual usage readback and customer fabric isolation: "+str(actual)+" status "+str(s))
s,body=req(owner,"/FreshAuth/Inventory/Index");check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="14.749"' in body,"Inventory consumption reconciliation")
print("ACTUAL CONSUMPTION HTTP PASS: matching lots, explicit posting, replay, insufficient stock, unit and role guards.")

# Financial projection: the original receipt was 26 KWD / 10m and 5 KWD / 20 pieces.
s,body=req(owner,card)
check(s==200 and 'data-cost-code="CI-UI-MAT" data-cost-amount="6.500"' in body and 'data-cost-code="CI-AQAD" data-cost-amount="0.500"' in body and 'data-material-cost="7.000"' in body,"Actual original lot costing")
for actor in (tailor,cashier):
    s,body=req(actor,card)
    check(s==200 and 'data-owner-cost=' not in body and 'data-cost-amount=' not in body and 'data-material-cost=' not in body,"Financial projection leaked")
check(req(admin,card)[0]==403,"Admin financial access")
print("ACTUAL COST HTTP PASS: original lot landed costs, exact 3-decimal total and owner-only financial projection.")

# Integrated batch: unused physical material return and actual allocated labour.
s,body=req(owner,card)
markup=re.search(r'<form[^>]*data-return-material="CI-UI-MAT"[^>]*>(.*?)</form>',body,re.S).group(1)
parser=Fields();parser.feed(markup);restore=parser.values;restore["lot"]=re.search(r'<option value="(\d+)"',markup).group(1)
restore.update(quantity="0.500",reason="Unused fabric returned",confirmed="true")
check(req(owner,consume,dict(restore,quantity="3"))[0]==409,"Excess return")
check(req(owner,consume,restore)[0]==302,"Return material")
check(req(owner,consume,restore)[0]==302,"Return replay")
check(req(owner,consume,dict(restore,quantity="0.501"))[0]==409,"Conflicting return replay")
s,body=req(owner,card);check('data-material-cost="5.700"' in body,"Net returned material cost")
s,body=req(owner,"/FreshAuth/Inventory/Index");check('data-stock-code="CI-UI-MAT" data-stock-balance="15.249"' in body,"Returned inventory reconciliation")
s,body=req(owner,card)
parser=Fields();parser.feed(re.search(r'<form[^>]*data-labour="true"[^>]*>(.*?)</form>',body,re.S).group(1));labour=parser.values
labour.update(amount="4.000",reason="Owner allocated actual labour",confirmed="true")
record="/FreshAuth/JobCards/RecordLabour"
check(req(owner,record,dict(labour,confirmed="false"))[0]==400,"Unconfirmed labour")
check(req(owner,record,dict(labour,amount="-1"))[0]==400,"Negative labour")
check(req(tailor,record,dict(labour,__RequestVerificationToken=change3["__RequestVerificationToken"]))[0]==403,"Tailor wage write denied")
check(req(owner,record,labour)[0]==302,"Record labour")
check(req(owner,record,labour)[0]==409,"Stale labour")
s,body=req(owner,card)
from decimal import Decimal
revenue=Decimal(re.search(r'data-order-revenue="([^"]+)"',body).group(1))
check('data-labour-cost="4.000"' in body and 'data-direct-cost="9.700"' in body and 'data-order-cost="9.700"' in body and ('data-order-margin="'+format(revenue-Decimal("9.700"),".3f")+'"') in body,"Direct cost/margin")
for actor in (tailor,cashier):
    s,body=req(actor,card);check(s==200 and 'data-labour-cost=' not in body and 'data-order-margin=' not in body and 'data-return-material=' not in body,"Financial/stock permission leakage")
print("MANUFACTURING BATCH HTTP PASS: unused return, net cost, labour allocation and provisional item/order margin.")

# Same booking engine, other channels, shipping and shared invoice numbering.
# The original accepted material order is a service; reuse its validated measurements.
# Build a separate line from the previously posted booking request.
s,body=req(cashier,"/FreshAuth/Pos/Booking");check(s==200,"Channel booking form")
parser=Fields();parser.feed(body);channel_token=parser.values["__RequestVerificationToken"]
s,body=req(cashier,"/FreshAuth/Pos/BookingCustomers?search=96598760001");customer_id=json.loads(body)[0]["id"]
s,body=req(cashier,"/FreshAuth/Pos/BookingProducts?search=CI-SERVICE");service_product=json.loads(body)[0]
s,body=req(cashier,"/FreshAuth/Pos/BookingItem?id="+str(service_product["id"]));measure=json.loads(body)["fields"][0]["id"]
channel_line={"productId":service_product["id"],"quantity":1,"sizeId":None,"colourId":None,"quotedPrice":service_product["price"],"measurements":[{"id":measure,"value":"100.25"}]}
channel_form={"requestKey":str(uuid.uuid4()),"customerId":customer_id,"payload":json.dumps([channel_line]),"__RequestVerificationToken":channel_token,"channel":"2","fulfillment":"1","notes":"Home appointment"}
book_path="/FreshAuth/Pos/Book"
confirm_quote(cashier,channel_form)
s,body=req(cashier,book_path,channel_form);check(s==200,"Home order "+str(s));home=json.loads(body)
check(home["invoiceNumber"].startswith("IBD-H-"),"Home invoice prefix")
check(req(cashier,book_path,dict(channel_form,notes="changed"))[0]==409,"Changed channel replay")
s,body=req(cashier,book_path,channel_form);check(s==200 and json.loads(body)["replayed"],"Home replay")
web=dict(channel_form,requestKey=str(uuid.uuid4()),channel="3",fulfillment="2",websiteRef="CI-WEB-001",area="Salmiya",block="1",street="2",house="3",notes="Door delivery")
check(req(cashier,book_path,dict(web,websiteRef=""))[0]==400,"Missing website reference")
check(req(cashier,book_path,dict(web,house=""))[0]==400,"Missing shipping address")
check(req(cashier,book_path,web)[0]==400,"Unconfigured shipping must be rejected")
def shipping_policy(code,days,charge):
    s,markup=req(owner,"/FreshAuth/Products/DeliverySettings");check(s==200,"Delivery settings")
    parser=Fields();parser.feed(re.search(r'<form[^>]*data-country="'+code+r'"[^>]*>(.*?)</form>',markup,re.S).group(1))
    return req(owner,"/FreshAuth/Products/SaveCountryPolicy",dict(parser.values,days=days,shipping=charge))[0]
check(shipping_policy("KW","10","2.125")==302,"Configure Kuwait shipping")
confirm_quote(cashier,web)
s,body=req(cashier,book_path,web);check(s==200,"Website delivery booking "+str(s)+" "+body[:160]);website=json.loads(body)
check(website["invoiceNumber"].startswith("IBD-W-") and website["grandTotal"]>=service_product["price"],"Website invoice and shipping")
check(req(cashier,book_path,dict(web,requestKey=str(uuid.uuid4())))[0]==409,"Duplicate website order")
check(req(cashier,"/FreshAuth/Pos/Payment?invoice="+website["invoiceNumber"])[0]==200,"Website order payment access")
check(req(cashier,"/FreshAuth/Pos/Payment?invoice="+home["invoiceNumber"])[0]==200,"Home order payment access")
print("SALES CHANNEL HTTP PASS: home, manual website, Kuwait delivery address, shared invoice numbering, replay and payment lookup.")

# GCC address is copied from the already validated customer record; ID is not projected.
check(shipping_policy("SA","14","4.500")==302,"Configure Saudi shipping")
s,body=req(cashier,"/FreshAuth/Pos/BookingCustomers?search=966512340001")
check(s==200 and json.loads(body)[0]["countryCode"]=="SA","Saudi customer search")
sa=json.loads(body)[0]
gcc=dict(channel_form,requestKey=str(uuid.uuid4()),customerId=sa["id"],channel="3",fulfillment="2",websiteRef="CI-WEB-SA-001",savedAddress="true")
check(req(cashier,book_path,dict(gcc,fulfillment="1"))[0]==400,"GCC pickup blocked")
confirm_quote(cashier,gcc)
s,body=req(cashier,book_path,gcc);check(s==200,"Saudi booking "+str(s)+" "+body[:160]);sa_order=json.loads(body)
check(Decimal(str(sa_order["grandTotal"]))==Decimal(str(service_product["price"]))+Decimal("4.500"),"Saudi shipping charge")
s,body=req(cashier,book_path,gcc);check(s==200 and json.loads(body)["replayed"],"GCC replay")
# Existing tailored order has passed QC; payment required before physical handover.
pay="/FreshAuth/Pos/Payment?invoice="+order["invoiceNumber"]
s,body=req(cashier,pay);check(s==200 and 'data-order-ready="true"' in body,"Order ready aggregation")
parser=Fields();parser.feed(body);payment=parser.values
handover="/FreshAuth/Pos/Handover"
handover_data={"orderId":order["id"],"confirmed":"true","__RequestVerificationToken":payment["__RequestVerificationToken"]}
check(req(cashier,handover,handover_data)[0]==409,"Unpaid handover blocked")
check(req(cashier,handover,dict(handover_data,orderId=home["id"]))[0]==409,"Incomplete job blocked")
check(req(cashier,handover,dict(handover_data,orderId=website["id"]))[0]==409,"Shipment not shop pickup")
paid={"orderId":order["id"],"requestKey":str(uuid.uuid4()),"method":"2","amount":str(order["grandTotal"]),"reference":"CI-KNET-HANDOVER","__RequestVerificationToken":payment["__RequestVerificationToken"]}
check(req(cashier,"/FreshAuth/Pos/Collect",paid)[0]==200,"Collect balance for handover")
s,body=req(cashier,pay);check(s==200 and 'data-handover="true"' in body,"Paid handover form")
parser=Fields();parser.feed(re.search(r'<form[^>]*data-handover="true"[^>]*>(.*?)</form>',body,re.S).group(1));hand=dict(parser.values,confirmed="true")
check(req(cashier,handover,dict(hand,confirmed="false"))[0]==400,"Unconfirmed handover")
check(req(cashier,handover,hand)[0]==302,"Complete handover")
check(req(cashier,handover,hand)[0]==302,"Handover replay")
s,body=req(cashier,pay);check(s==200 and 'data-order-status="6"' in body and 'data-handover=' not in body,"Delivered readback")
print("GCC AND HANDOVER HTTP PASS: Saudi address snapshot, country rate, replay, full payment and all-item QC guard.")

# Existing Saudi order: reject early shipment, complete QC, pay, record a manually confirmed courier handover.
ship_page="/FreshAuth/Pos/Shipment?id="+str(sa_order["id"])
s,body=req(cashier,ship_page);check(s==200 and 'data-shipment-create=' not in body,"Early shipping blocked")
ship_post="/FreshAuth/Pos/RecordShipment";status_post="/FreshAuth/Pos/ShipmentStatus"
s,body=req(cashier,"/FreshAuth/Pos/Payment?invoice="+sa_order["invoiceNumber"]);parser=Fields();parser.feed(body);ship_token=parser.values["__RequestVerificationToken"]
shipment={"orderId":sa_order["id"],"key":str(uuid.uuid4()),"reference":"CI-COURIER-REF","tracking":"CI-TRACK-001","weight":"1.250","pieces":"1","cost":"3.750","confirmed":"true","__RequestVerificationToken":ship_token}
check(req(cashier,ship_post,shipment)[0]==409,"Premature shipment rejected")
s,body=req(tailor,job);target=re.search(r'data-job-invoice="'+re.escape(sa_order["invoiceNumber"])+r'" data-job-id="(\d+)"',body);check(target is not None,"GCC tailor assigned")
sa_card="/FreshAuth/JobCards/Card?id="+target.group(1)
for i in range(3):
    s,body=req(tailor,sa_card);check(s==200 and req(tailor,update,production(body))[0]==302,"GCC production")
s,body=req(cashier,sa_card);check(req(cashier,qc,dict(qc_fields(body),**{"pass":"true","reason":"Checked for courier"}))[0]==302,"GCC QC")
check(req(cashier,ship_post,shipment)[0]==409,"Unpaid shipping denied")
check(req(cashier,"/FreshAuth/Pos/Collect",{"orderId":sa_order["id"],"requestKey":str(uuid.uuid4()),"method":"2","amount":str(sa_order["grandTotal"]),"reference":"CI-KNET-GCC","__RequestVerificationToken":ship_token})[0]==200,"GCC balance payment")
s,body=req(cashier,ship_page);check(s==200 and 'data-shipment-create="true"' in body,"Shipment entry available")
check(req(cashier,ship_post,dict(shipment,confirmed="false"))[0]==400,"Unconfirmed shipment")
check(req(cashier,ship_post,dict(shipment,weight="0"))[0]==400,"Invalid weight")
check(req(cashier,ship_post,shipment)[0]==302,"Record shipment")
check(req(cashier,ship_post,shipment)[0]==302,"Shipment replay")
check(req(cashier,ship_post,dict(shipment,tracking="OTHER"))[0]==409,"Shipment replay conflict")
check(req(cashier,ship_post,dict(shipment,key=str(uuid.uuid4())))[0]==409,"Duplicate shipment")
check(req(tailor,ship_page)[0]==403,"Tailor address access denied")
def ship_status():
    s,body=req(cashier,ship_page);check(s==200,"Shipment page reload")
    parser=Fields();parser.feed(re.search(r'<form[^>]*data-shipment-update="true"[^>]*>(.*?)</form>',body,re.S).group(1));return parser.values
transit=dict(ship_status(),next="4",reason="Carrier dashboard confirmed",confirmed="true")
check(req(cashier,status_post,transit)[0]==302,"In transit")
check(req(cashier,status_post,transit)[0]==409,"Stale transit")
failed=dict(ship_status(),next="8",reason="Failed delivery reported",confirmed="true")
check(req(cashier,status_post,failed)[0]==302,"Failed delivery record")
check(req(cashier,status_post,dict(ship_status(),next="4",reason="Retry in transit",confirmed="true"))[0]==302,"Retry transit")
check(req(cashier,status_post,dict(ship_status(),next="6",reason="Delivered proof confirmed",confirmed="true"))[0]==302,"Courier delivered")
s,body=req(cashier,ship_page);check(s==200 and 'data-shipment-status="6"' in body and 'data-tracking="CI-TRACK-001"' in body and 'data-shipment-update=' not in body,"Delivered tracking readback")
# Customer receipt is scoped and omits all measurements, material usage and financial cost.
receipt="/FreshAuth/Pos/Receipt?id="+str(order["id"])
s,body=req(cashier,receipt);check(s==200 and 'data-receipt-balance="0.000"' in body and 'data-receipt="'+order["invoiceNumber"]+'"' in body,"Paid receipt")
check("IBDAA Atelier CI" in body and "CI Shop Address" in body and "CI Receipt Footer" in body and "receipt@example.test" in body,"Receipt uses configured shop details")
check("100.25" not in body and "Customer linen" not in body and "CI-UI-MAT" not in body and "Recorded labour" not in body,"Receipt privacy")
check(req(tailor,receipt)[0]==403,"Tailor receipt denied")
s,body=req(cashier,"/FreshAuth/Pos/Receipt?id="+str(sa_order["id"]));check(s==200 and 'data-receipt-total="'+format(Decimal(str(sa_order["grandTotal"])),".3f")+'"' in body and 'data-receipt-balance="0.000"' in body,"GCC paid receipt")
check(req(cashier,"/FreshAuth/Pos/ReceiptPdf?id="+str(order["id"])+"&paper=bad")[0]==400,"Invalid paper")
print("SHIPMENT AND RECEIPT HTTP PASS: confirmed tracking, payment/QC guards, retry, delivered, receipt privacy and totals.")
