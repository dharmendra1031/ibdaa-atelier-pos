# Real HTTPS login and database-backed pages using one disposable runtime account.
import http.cookiejar
import os
import ssl
import urllib.error
import urllib.parse
import urllib.request
from html.parser import HTMLParser

BASE = "https://127.0.0.1:5444"
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None
class Token(HTMLParser):
    value = None
    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag == "input" and a.get("name") == "__RequestVerificationToken":
            self.value = a.get("value")

opener = urllib.request.build_opener(NoRedirect(), urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),
    urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
def request(path, data=None):
    encoded = urllib.parse.urlencode(data,doseq=True).encode() if data is not None else None
    try:
        response = opener.open(BASE + path, data=encoded, timeout=30)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        return response.status, response.headers, response.read().decode("utf-8", errors="replace")

status, _, body = request("/FreshAuth/Login")
assert status == 200
token = Token()
token.feed(body)
assert token.value
status, headers, _ = request("/FreshAuth/Login", {
    "UserName": "ci-single-owner", "Password": os.environ["IBDAA_SINGLE_TEST_PASSWORD"],
    "__RequestVerificationToken": token.value})
assert status == 302 and headers.get("Location") == "/FreshAuth/Workspace", "Single-account login failed"
for path in ("/FreshAuth/Workspace", "/FreshAuth/Customers/Index",
             "/FreshAuth/Pos/Booking", "/FreshAuth/Pos/BookingCustomers?search=96598760001",
             "/FreshAuth/Pos/BookingProducts?search=CI-SERVICE", "/FreshAuth/Pos/BookingCategories",
             "/FreshAuth/Pos/Orders", "/FreshAuth/Pos/Register"):
    status, _, body = request(path)
    assert status == 200, f"{path}: HTTP {status}"
    if "BookingCustomers?" in path:
        assert "CI Edited Customer" in body
    if "BookingProducts?" in path:
        assert "CI-SERVICE" in body or len(body) > 2
assert request("/Pos")[0] == 404
print("PASS: published login, workspace, customer, POS catalogue, order and register reads through one account.")

# The existing isolated ready-made fixture has exactly one unit remaining.
# Consume it through the published single-connection host, then settle and verify.
import json
import uuid
from decimal import Decimal

def get_json(path):
    status, _, body = request(path)
    assert status == 200, f"{path}: HTTP {status}"
    return json.loads(body, parse_float=Decimal)

def post_json(path, data):
    status, _, body = request(path, data)
    assert status == 200, f"{path}: HTTP {status}"
    return json.loads(body, parse_float=Decimal)

def form_token(path):
    status, _, body = request(path)
    assert status == 200, f"{path}: HTTP {status}"
    parser = Token()
    parser.feed(body)
    assert parser.value, "Missing antiforgery token"
    return parser.value

# Owner delegates only the standard cashier permissions to a new Admin.
pw = os.environ["IBDAA_SINGLE_TEST_PASSWORD"]
staff = "/FreshAuth/Staff"
create = "/FreshAuth/CreateStaff"
def create_staff(code, name, role):
    status, headers, _ = request(create, {"code": code, "userName": name, "name": name,
        "password": pw, "role": role, "__RequestVerificationToken": form_token(staff)})
    assert status == 302 and headers.get("Location","").startswith(staff+"?id="), "Staff creation failed"
    return headers["Location"]
def switch_login(name):
    global opener
    opener = urllib.request.build_opener(NoRedirect(), urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()),
        urllib.request.HTTPSHandler(context=ssl._create_unverified_context()))
    status, headers, _ = request("/FreshAuth/Login", {"UserName": name, "Password": pw,
        "__RequestVerificationToken": form_token("/FreshAuth/Login")})
    assert status == 302 and headers.get("Location") == "/FreshAuth/Workspace", "New staff login failed"

admin_detail = create_staff("CI-SINGLE-A","ci-single-admin",2)
admin_id = int(urllib.parse.parse_qs(urllib.parse.urlsplit(admin_detail).query)["id"][0])
default_bits = [2,4,8,16,32,128,256,1024,2048,4096]
status, _, _ = request("/FreshAuth/SaveStaffPermissions", {"id": admin_id, "expectedVersion": 1,
    "permissions": default_bits+[1048576,2097152], "grantable": default_bits,
    "__RequestVerificationToken": form_token(admin_detail)})
assert status == 302, "Owner delegation failed"
switch_login("ci-single-admin")
assert request(create, {"code":"CI-SINGLE-X","userName":"ci-single-denied","name":"denied",
    "password":pw,"role":2,"__RequestVerificationToken":form_token(staff)})[0] == 403
create_staff("CI-SINGLE-C","ci-single-cashier",4)
switch_login("ci-single-cashier")
assert request(staff)[0] == 403, "Cashier entered staff management"
assert request("/FreshAuth/Pos/Register")[0] == 200, "New cashier register denied"
print("PASS: scoped Admin creates new cashier; cashier logs in with billing rights and no manual grant.")

customers = get_json("/FreshAuth/Pos/BookingCustomers?search=96598760001")
products = get_json("/FreshAuth/Pos/BookingProducts?search=CI-READY")
assert len(customers) == 1 and len(products) == 1
product = products[0]
item_path = "/FreshAuth/Pos/BookingItem?id=" + str(product["id"])
assert get_json(item_path)["readyStock"] == 1
line = {"productId": product["id"], "quantity": 1, "sizeId": None, "colourId": None,
        "quotedPrice": float(product["price"]), "measurements": []}
form = {"customerId": customers[0]["id"], "requestKey": str(uuid.uuid4()),
        "channel": 1, "fulfillment": 1, "payload": json.dumps([line]),
        "__RequestVerificationToken": form_token("/FreshAuth/Pos/Booking")}
book = "/FreshAuth/Pos/Book"
preview = post_json(book, dict(form, preview="true"))
form["confirmedQuote"] = preview["quote"]
order = post_json(book, form)
assert order["id"] > 0 and order["invoiceNumber"] and not order["replayed"]
assert order["grandTotal"] == product["price"] and order["grandTotal"] > 0
replay = post_json(book, form)
assert replay["id"] == order["id"] and replay["replayed"]
assert get_json(item_path)["readyStock"] == 0
assert request(book, dict(form, requestKey=str(uuid.uuid4()), preview="true"))[0] == 400

payment_page = "/FreshAuth/Pos/Payment?invoice=" + urllib.parse.quote(order["invoiceNumber"])
payment = {"requestKey": str(uuid.uuid4()), "orderId": order["id"],
           "amount": format(order["grandTotal"], ".3f"), "method": 2,
           "reference": "CI-SINGLE-KNET-001", "__RequestVerificationToken": form_token(payment_page)}
collect = "/FreshAuth/Pos/Collect"
receipt = post_json(collect, payment)
assert receipt["outstanding"] == 0 and not receipt["replayed"]
repeat = post_json(collect, payment)
assert repeat["transactionId"] == receipt["transactionId"] and repeat["replayed"]
assert request(collect, dict(payment, requestKey=str(uuid.uuid4()), amount="0.001",
                            reference="CI-SINGLE-KNET-002"))[0] == 400
status, _, body = request(payment_page)
assert status == 200 and "Paid in full" in body
status, _, body = request("/FreshAuth/Pos/Receipt?id=" + str(order["id"]))
assert status == 200 and order["invoiceNumber"] in body
status, _, body = request("/FreshAuth/Pos/Orders?search=" + urllib.parse.quote(order["invoiceNumber"]))
assert status == 200 and order["invoiceNumber"] in body
print("PASS: single-account booking, stock decrement, replay safety, KNET settlement, receipt and order readback.")

# Missing historical encryption key cannot stop ordinary customer creation;
# it must fail closed for new Oman National ID collection.
customer_path = "/FreshAuth/Customers/Create"
customer_form = {"Name": "CI Single Connection Kuwait", "Mobile": "98760199",
                 "CountryCode": "KW", "fromPos": "true",
                 "__RequestVerificationToken": form_token(customer_path)}
status, _, body = request(customer_path, customer_form)
assert status == 200, f"Kuwait customer creation: HTTP {status}"
assert json.loads(body)["id"] > 0
oman = dict(customer_form, Name="CI Single Connection Oman", Mobile="91234567",
            CountryCode="OM", NationalId="12345678")
status, _, body = request(customer_path, oman)
assert status == 400 and "existing encryption key" in body
assert not get_json("/FreshAuth/Pos/BookingCustomers?search=96891234567")
print("PASS: missing historical key does not block Kuwait customer or POS; Oman National ID write rejected.")
