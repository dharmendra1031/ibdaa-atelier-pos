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
s,body=req(owner,endpoint+service);check(s==200,"POS material suggestions")
rows=json.loads(body);check(len(rows)==1 and rows[0]["code"]=="CI-UI-MAT" and rows[0]["quantityPerPiece"]==2.125 and rows[0]["available"]==17.249,"POS material quantities")
check(set(rows[0])=={"id","code","name","nameAr","colour","colourAr","unit","quantityPerPiece","available"},"Cost or unexpected fields exposed")
check(req(owner,endpoint+product)[0]==400,"Inactive product suggestions accepted")
check(req(owner,endpoint+"-1")[0]==400,"Invalid POS product")
check(req(owner,"/FreshAuth/Pos/Booking")[0]==200,"Booking page")
print("POS MATERIAL HTTP PASS: active suggestions, exact stock, no costs and inactive product rejection.")
