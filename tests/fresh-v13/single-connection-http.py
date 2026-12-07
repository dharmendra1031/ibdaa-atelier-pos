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
    encoded = urllib.parse.urlencode(data).encode() if data is not None else None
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
