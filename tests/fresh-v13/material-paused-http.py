"""Disposable CI: verify the material-paused operational scope, without posting real orders."""
import http.cookiejar
import json
import os
import ssl
import urllib.error
import urllib.parse
import urllib.request
import uuid
from html.parser import HTMLParser

BASE = "https://127.0.0.1:5444"

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None

class Token(HTMLParser):
    def __init__(self):
        super().__init__()
        self.value = None
    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag == "input" and a.get("name") == "__RequestVerificationToken":
            self.value = a.get("value")

def token(markup):
    parser = Token()
    parser.feed(markup)
    assert parser.value
    return parser.value

def request(client, path, form=None):
    try:
        response = client.open(BASE + path,
            data=None if form is None else urllib.parse.urlencode(form).encode(), timeout=30)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        return response.status, response.read().decode("utf-8", errors="replace")

def login(username):
    jar = http.cookiejar.CookieJar()
    client = urllib.request.build_opener(NoRedirect(), urllib.request.HTTPCookieProcessor(jar),
        urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
    status, markup = request(client, "/login")
    assert status == 200
    status, _ = request(client, "/login", {
        "UserName": username, "Password": os.environ["IBDAA_AUTH_FIXTURE_PASSWORD"],
        "__RequestVerificationToken": token(markup)})
    assert status == 302, "Fixture login failed"
    return client

owner = login("ci-auth-owner")
status, dashboard = request(owner, "/dashboard")
assert status == 200
for module in ("materials", "mapping", "material-report"):
    assert f'data-module="{module}"' not in dashboard, "Paused navigation visible"
for path in ("/materials", "/product-materials", "/inventory/usage", "/purchases/supplier-comparison"):
    assert request(owner, path)[0] == 404, "Paused module accessible: " + path
status, purchases = request(owner, "/purchases")
assert status == 200 and 'value="M:' not in purchases, "Raw material purchase option visible"
assert request(owner, "/inventory")[0] == 200, "Ready-made stock unavailable"
assert request(owner, "/suppliers")[0] == 200, "Ready-made supply source unavailable"
status, result = request(owner, "/purchases/receive", {
    "key": str(uuid.uuid4()), "supplier": 1, "invoice": "CI-PAUSED-RAW",
    "date": "2026-01-01", "confirmed": "true",
    "lines[0].Item": "M:1", "lines[0].Quantity": 1, "lines[0].PurchaseAmount": 1,
    "__RequestVerificationToken": token(purchases)})
assert status == 400 and "Only ready-made" in result, "Raw purchase not rejected"

cashier = login("ci-auth-cashier")
status, markup = request(cashier, "/pos")
assert status == 200 and 'data-materials-enabled="false"' in markup
assert request(cashier, "/pos/booking-materials?id=1")[0] == 404
status, products = request(cashier, "/pos/booking-products?search=CI-SERVICE")
assert status == 200
product = json.loads(products)[0]
status, item_json = request(cashier, "/pos/booking-item?id=" + str(product["id"]))
assert status == 200
item = json.loads(item_json)
status, customers_json = request(cashier, "/pos/booking-customers?search=96598760001")
assert status == 200
customer = json.loads(customers_json)[0]
line = {"productId": product["id"], "quantity": 1, "quotedPrice": product["price"],
        "measurements": [{"id": item["fields"][0]["id"], "value": "100.25", "method": 2}]}
form = {"requestKey": str(uuid.uuid4()), "customerId": customer["id"],
        "preview": "true", "payload": json.dumps([line]), "__RequestVerificationToken": token(markup)}
status, rejected = request(cashier, "/pos/book", dict(form,
    payload=json.dumps([dict(line, materials=[{"materialId": 1, "quantity": 1}])])))
assert status == 400 and "Material management is disabled" in rejected
status, quote = request(cashier, "/pos/book", form)
assert status == 200, "Material-free delivery preview failed: " + quote[:150]
assert json.loads(quote)["id"] == 0 and json.loads(quote)["quote"], "Invalid delivery preview"
print("MATERIAL PAUSED HTTP PASS: navigation, direct route denial, raw purchase rejection, stock access and tailoring delivery preview without materials.")
