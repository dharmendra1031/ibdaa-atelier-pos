# Disposable loopback HTTPS acceptance only.
import datetime
import uuid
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
    def redirect_request(self, req, fp, code, msg, headers, newurl): return None
def browser():
    return urllib.request.build_opener(NoRedirect(),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
def req(b,path,data=None):
    try: r=b.open(BASE+path,data=urllib.parse.urlencode(data,doseq=True).encode() if data is not None else None,timeout=30)
    except urllib.error.HTTPError as e: r=e
    with r: return r.code,r.read().decode("utf-8",errors="replace")
def check(ok,msg):
    if not ok: raise RuntimeError(msg)
class Fields(HTMLParser):
    def __init__(self): super().__init__();self.values={}
    def handle_starttag(self,tag,attrs):
        a=dict(attrs)
        if tag=="input" and a.get("name"):self.values[a["name"]]=a.get("value","")
def fields(page):
    p=Fields();p.feed(page);return p.values
def form(page,attr):
    return fields(re.search(r'<form[^>]*'+attr+r'[^>]*>(.*?)</form>',page,re.S).group(1))
def authenticated(suffix,role):
    jar=http.cookiejar.MozillaCookieJar(os.environ["IBDAA_BOOKING_COOKIE_FILE"]+suffix)
    jar.load(ignore_discard=True,ignore_expires=True)
    b=urllib.request.build_opener(NoRedirect(),urllib.request.HTTPCookieProcessor(jar),urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
    s,body=req(b,"/FreshAuth/Workspace")
    check(s==200 and ('id="fresh-role">'+role) in body,"Existing authenticated "+role+" fixture unavailable")
    return b
owner=authenticated(".owner","Owner")
admin=authenticated(".admin","Admin")
m="/FreshAuth/Materials/Index";sup="/FreshAuth/Materials/Suppliers";p="/FreshAuth/Purchases/Index"
s,body=req(owner,m);check(s==200 and "CI-FABRIC" in body,"Master list missing")
data=form(body,'data-master="material"')
data.update(code="CI-UI-MAT",name="CI UI fabric",nameAr="قماش",type="1",unit="1",colour="Green",threshold="1.500",active="true")
check(req(owner,"/FreshAuth/Materials/SaveMaterial",data)[0]==302,"Material create")
check(req(owner,"/FreshAuth/Materials/SaveMaterial",data)[0]==409,"Duplicate material")
s,body=req(owner,sup);check(s==200 and "CI-AGENT" in body,"Supplier list missing")
data=form(body,'data-master="supplier"')
data.update(code="CI-UI-SUP",name="CI UI supplier",country="MA",type="1",active="true")
check(req(owner,"/FreshAuth/Materials/SaveSupplier",data)[0]==302,"Supplier create")
s,body=req(owner,p);check(s==200,"Purchase page missing")
supplier=re.search(r'<option value="(\d+)">CI-UI-SUP',body).group(1)
fabric=re.search(r'<option value="(M:\d+)">CI-UI-MAT',body).group(1)
aqad=re.search(r'<option value="(M:\d+)">CI-AQAD',body).group(1)
f=form(body,'data-purchase="receive"')
# Only submit the form's request key and anti-forgery token, not unrelated empty rows.
data={"key":f["key"],"__RequestVerificationToken":f["__RequestVerificationToken"],"supplier":supplier,"invoice":"CI-RECEIPT-1","date":(datetime.datetime.now(datetime.timezone.utc)+datetime.timedelta(hours=3)).date().isoformat(),"confirmed":"true",
"lines[0].Item":fabric,"lines[0].Quantity":"10.000","lines[0].PurchaseAmount":"20.000","lines[0].AgentFee":"2.000","lines[0].Shipping":"3.000","lines[0].Transport":"1.000",
"lines[1].Item":aqad,"lines[1].Quantity":"20","lines[1].PurchaseAmount":"4.000","lines[1].OtherExpense":"1.000"}
check(req(owner,"/FreshAuth/Purchases/Receive",dict(data,confirmed="false"))[0]==400,"Unconfirmed receipt")
check(req(owner,"/FreshAuth/Purchases/Receive",data)[0]==302,"Receipt failed")
check(req(owner,"/FreshAuth/Purchases/Receive",data)[0]==302,"Replay failed")
check(req(owner,"/FreshAuth/Purchases/Receive",dict(data,invoice="CI-CHANGED"))[0]==409,"Conflicting replay accepted")
check(req(owner,"/FreshAuth/Purchases/Receive",dict(data,key=str(uuid.uuid4())))[0]==409,"Duplicate supplier invoice with new request key accepted")
invalid=dict(data,key=str(uuid.uuid4()),invoice="CI-INVALID-LINE")
invalid["lines[1].Quantity"]="1.500"
check(req(owner,"/FreshAuth/Purchases/Receive",invalid)[0]==400,"Fractional piece purchase accepted")
s,body=req(owner,p);check(s==200 and "CI-RECEIPT-1" in body and "31.000" in body,"Landed total not rendered")
lot=re.search(r'<tr data-lot="(\d+)" data-item="CI-UI-MAT">',body).group(1)
r=form(body,'data-purchase-return="'+lot+'"')
ret={"key":r["key"],"line":lot,"qty":"2.500","reason":"CI return","confirmed":"true","__RequestVerificationToken":r["__RequestVerificationToken"]}
check(req(owner,"/FreshAuth/Purchases/Return",ret)[0]==302,"Return failed")
check(req(owner,"/FreshAuth/Purchases/Return",ret)[0]==302,"Return replay failed")
s,body=req(owner,p);check(s==200 and 'data-available="7.500"' in body,"Lot balance")
r=form(body,'data-purchase-return="'+lot+'"')
check(req(owner,"/FreshAuth/Purchases/Return",dict(ret,key=r["key"],qty="8.000",__RequestVerificationToken=r["__RequestVerificationToken"]))[0]==409,"Over-return accepted")
for path in (m,sup,p):check(req(admin,path)[0]==403,"Non-owner master/cost disclosure")
check(req(owner,"/FreshAuth/Purchases/Return",{"line":lot})[0]==400,"Missing CSRF")
print("PURCHASE HTTP PASS: master UI, receipt, landed cost, replay, physical return, over-return and owner-only access.")

inventory="/FreshAuth/Inventory/Index"
adjust="/FreshAuth/Inventory/Adjust"
s,body=req(owner,inventory)
check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="7.500"' in body,"Inventory summary")
adj=form(body,'data-adjust="'+lot+'"')
waste={"key":adj["key"],"line":lot,"previous":adj["previous"],"kind":"3","qty":"1.000","reason":"CI waste","confirmed":"true","__RequestVerificationToken":adj["__RequestVerificationToken"]}
check(req(owner,adjust,dict(waste,confirmed="false"))[0]==400,"Unconfirmed waste")
check(req(owner,adjust,waste)[0]==302,"Wastage")
check(req(owner,adjust,waste)[0]==302,"Wastage replay")
check(req(owner,adjust,dict(waste,key=str(uuid.uuid4())))[0]==409,"Stale adjustment")
check(req(owner,adjust,dict(waste,qty="2.000"))[0]==409,"Conflicting replay")
s,body=req(owner,inventory);check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="6.500"' in body,"Wastage balance")
adj=form(body,'data-adjust="'+lot+'"')
count=dict(waste,key=adj["key"],previous=adj["previous"],kind="4",qty="6.000",reason="CI count",__RequestVerificationToken=adj["__RequestVerificationToken"])
check(req(owner,adjust,dict(count,qty="8.000"))[0]==409,"Count above net receipt")
check(req(owner,adjust,count)[0]==302,"Stock count")
check(req(owner,adjust,count)[0]==302,"Count replay")
s,body=req(owner,inventory);check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="6.000"' in body,"Count balance")
adj=form(body,'data-adjust="'+lot+'"')
restore=dict(count,key=adj["key"],previous=adj["previous"],qty="6.250",reason="CI recount correction",__RequestVerificationToken=adj["__RequestVerificationToken"])
check(req(owner,adjust,restore)[0]==302,"Positive recount correction")
s,body=req(owner,inventory);check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="6.250"' in body,"Recount balance")
check(req(admin,inventory)[0]==403,"Unauthorized inventory")
check(req(owner,adjust,{"line":lot})[0]==400,"Adjustment CSRF")
print("INVENTORY HTTP PASS: stock totals, wastage, count, positive recount, stale/replay guards and access.")

# Exercise the smallest supported quantity, not only whole or quarter metres.
adj=form(body,'data-adjust="'+lot+'"')
precise=dict(restore,key=adj["key"],previous=adj["previous"],qty="6.249",reason="CI millimetre recount",__RequestVerificationToken=adj["__RequestVerificationToken"])
check(req(owner,adjust,precise)[0]==302,"0.001 metre count")
s,body=req(owner,inventory)
check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="6.249"' in body,"Count lost third decimal")

# Comparison reads original receipt rates, not the remaining lot's quantity.
comparison="/FreshAuth/Purchases/SupplierComparison"
s,body=req(owner,comparison)
check(s==200,"Comparison page")
mid=re.search(r'<option[^>]*value="(\d+)"[^>]*data-material-code="CI-UI-MAT"',body).group(1)
s,body=req(owner,comparison+"?material="+mid)
check(s==200 and 'data-country="MA" data-purchase-rate="2.000000000" data-landed-rate="2.600000000"' in body,"Historical purchase/landed rate mismatch")
check(req(admin,comparison+"?material="+mid)[0]==403,"Comparison cost disclosure")
check(req(owner,comparison+"?material=-1")[0]==400,"Invalid comparison material")
check(req(owner,comparison+"?material=2147483647")[0]==400,"Unknown comparison material")
print("SUPPLIER COMPARISON HTTP PASS: original receipt rates, validation and owner-only access.")

# Drafts reuse purchase rows without creating stock or changing historical rates.
s,body=req(owner,p)
draft_form=form(body,'data-purchase="receive"')
draft_data=dict(data,key=draft_form["key"],invoice="CI-DRAFT-1",saveDraft="true",confirmed="false",__RequestVerificationToken=draft_form["__RequestVerificationToken"])
check(req(owner,"/FreshAuth/Purchases/Receive",draft_data)[0]==302,"Save draft")
check(req(owner,"/FreshAuth/Purchases/Receive",draft_data)[0]==302,"Draft replay")
s,body=req(owner,p)
check('data-draft-invoice="CI-DRAFT-1"' in body and 'data-purchase-invoice="CI-DRAFT-1"' not in body,"Draft shown as receipt")
draft_id=re.search(r'<tr data-draft-invoice="CI-DRAFT-1">.*?data-draft-id="(\d+)"',body,re.S).group(1)
s,body=req(owner,inventory);check(s==200 and 'data-stock-code="CI-UI-MAT" data-stock-balance="6.249"' in body,"Draft increased stock")
s,body=req(owner,comparison+"?material="+mid)
check('data-landed-rate="2.600000000"' in body and "CI-DRAFT-1" not in body,"Draft changed historical comparison")
s,body=req(owner,p+"?draftId="+draft_id);check(s==200,"Open draft")
edit_fields=form(body,'data-purchase="receive"')
check(edit_fields["lines[0].Quantity"]=="10.000","Draft line readback")
edit=dict(draft_data,key=edit_fields["key"],draftId=draft_id,expected=edit_fields["expected"],__RequestVerificationToken=edit_fields["__RequestVerificationToken"])
edit["lines[0].Quantity"]="11.000"
check(req(owner,"/FreshAuth/Purchases/Receive",edit)[0]==302,"Edit draft")
check(req(owner,"/FreshAuth/Purchases/Receive",edit)[0]==409,"Stale edit")
s,body=req(owner,p+"?draftId="+draft_id);check(s==200,"Reload draft")
edit_fields=form(body,'data-purchase="receive"')
post=dict(edit,expected=edit_fields["expected"],saveDraft="false",confirmed="true",__RequestVerificationToken=edit_fields["__RequestVerificationToken"])
check(req(owner,"/FreshAuth/Purchases/Receive",dict(post,confirmed="false"))[0]==400,"Unconfirmed draft posting")
check(req(owner,"/FreshAuth/Purchases/Receive",post)[0]==302,"Post draft receipt")
check(req(owner,"/FreshAuth/Purchases/Receive",post)[0]==302,"Draft posting replay")
s,body=req(owner,inventory);check('data-stock-code="CI-UI-MAT" data-stock-balance="17.249"' in body,"Draft receipt stock")
s,body=req(owner,p);draft_form=form(body,'data-purchase="receive"')
cancel_data=dict(draft_data,key=draft_form["key"],invoice="CI-CANCEL-DRAFT",__RequestVerificationToken=draft_form["__RequestVerificationToken"])
check(req(owner,"/FreshAuth/Purchases/Receive",cancel_data)[0]==302,"Second draft")
s,body=req(owner,p)
cancel_id=re.search(r'<tr data-draft-invoice="CI-CANCEL-DRAFT">.*?data-draft-id="(\d+)"',body,re.S).group(1)
s,body=req(owner,p+"?draftId="+cancel_id)
c=form(body,'data-cancel-draft="'+cancel_id+'"')
check(req(owner,"/FreshAuth/Purchases/CancelDraft",c)[0]==302,"Cancel draft")
check(req(owner,"/FreshAuth/Purchases/CancelDraft",c)[0]==302,"Cancel replay")
check(req(owner,p+"?draftId="+cancel_id)[0]==400,"Cancelled draft still editable")
check(req(admin,p+"?draftId="+draft_id)[0]==403,"Draft cost disclosed")
s,body=req(owner,inventory);check('data-stock-code="CI-UI-MAT" data-stock-balance="17.249"' in body,"Cancelled draft mutated stock")
print("PURCHASE DRAFT HTTP PASS: save, edit, stale, cancel, post, replay and stock isolation.")
