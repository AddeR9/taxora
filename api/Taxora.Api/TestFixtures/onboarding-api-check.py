"""Exercise real cookie/CSRF login and profile gate against local CI API only."""
import http.cookiejar
import json
import pathlib
import re
import sys
import urllib.error
import urllib.request

BASE = "http://127.0.0.1:5080"
LOG = pathlib.Path(sys.argv[1])

def session(email):
    client = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    def request(path, method="GET", payload=None, status=200):
        headers = {}
        if method != "GET":
            headers["X-Taxora-CSRF"] = request("/api/auth/csrf")["token"]
            headers["Content-Type"] = "application/json"
        data = json.dumps(payload or {}).encode() if method != "GET" else None
        req = urllib.request.Request(BASE + path, data=data, method=method, headers=headers)
        try:
            with client.open(req) as response:
                actual, body = response.status, response.read()
        except urllib.error.HTTPError as response:
            actual, body = response.code, response.read()
        assert actual == status, (path, actual, status, body)
        return json.loads(body) if body else None
    request("/api/auth/email/start", "POST", {"email": email})
    codes = re.findall(r"Taxora verification code for " + re.escape(email) + r": ([0-9]{6})", LOG.read_text())
    assert codes, "No local development login code"
    request("/api/auth/email/verify", "POST", {"email": email, "code": codes[-1]})
    return request

for portal, email in [("taxi", "onboarding-taxi@example.test"), ("agency", "onboarding-agency@example.test")]:
    request = session(email)
    path = "/api/account/profile?portal=" + portal
    initial = request(path)
    assert not initial["complete"]
    assert initial["email"] == email
    assert request("/api/agencies/clients", status=403)["code"] == "profile_incomplete"
    assert request("/api/account/reporting-centers", status=403)["code"] == "profile_incomplete"
    request("/api/agencies/mine")
    data = {"companyName": "Testbolag", "firstName": "Test", "lastName": "Person", "phoneNumber": "", "organizationNumber": ""}
    request(path, "PUT", data, status=400)
    data["phoneNumber"] = "070 123 45 67"
    data["organizationNumber"] = "invalid"
    request(path, "PUT", data, status=400)
    data["organizationNumber"] = ""
    saved = request(path, "PUT", data)
    assert saved["complete"] and saved["organizationNumber"] is None
    loaded = request(path)
    assert loaded["complete"] and loaded["phoneNumber"] == data["phoneNumber"]
    request("/api/agencies/clients")
    if portal == "agency":
        # Agency onboarding must not provision an unrelated taxi organization.
        assert not request("/api/account/profile?portal=taxi")["complete"]
    else:
        request("/api/account/reporting-centers")
        assert request("/api/account/notifications") == []
        missing_id = "00000000-0000-0000-0000-000000000001"
        assert request("/api/account/notifications/read", "POST", [missing_id])["readAt"]
        request("/api/account/notifications/read", "POST", [missing_id] * 31, status=400)
        assert request("/api/account/notifications") == []
    request("/api/auth/logout", "POST")
    assert not request("/api/auth/me")["authenticated"]

print("Onboarding API checks passed")
