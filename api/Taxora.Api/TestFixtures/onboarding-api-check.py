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
    assert request("/api/agencies/review-queue", status=403)["code"] == "profile_incomplete"
    assert request("/api/agencies/clients/monthly-overview?month=2026-10", status=403)["code"] == "profile_incomplete"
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
        overview = "/api/agencies/clients/monthly-overview?month=2026-10"
        queue = "/api/agencies/review-queue"
        empty_queue = {"summary": {"receipt": 0, "invoice": 0, "other": 0, "report": 0, "documents": 0}, "total": 0, "rows": []}
        assert request(queue) == empty_queue
        assert request(queue + "?kind=report&month=unassigned") == empty_queue
        request(queue + "?month=2026-13", status=400)
        request(queue + "?kind=invalid", status=400)
        request(queue + "?page=-1", status=400)
        assert request(overview) == []
        request("/api/agencies/clients/monthly-overview?month=2026-13", status=400)
        request("/api/agencies/clients/monthly-overview", status=400)
        firms = request("/api/agencies/mine")
        if not firms:
            request("/api/agencies/create", "POST", {"name": "Testbyrå", "organizationNumber": "556016-0680"})
            firms = request("/api/agencies/mine")
        customer_email = "monthly-overview-customer@example.test"
        customer = session(customer_email)
        customer("/api/account/profile?portal=taxi", "PUT", data)
        assert customer(overview) == []
        request("/api/agencies/" + firms[0]["id"] + "/invite-customer", "POST", {"email": customer_email})
        assert request(overview) == []  # pending links cannot disclose data
        assert request(queue) == empty_queue
        invitations = customer("/api/account/agency/invitations")
        assert len(invitations) == 1
        customer("/api/account/agency/invitations/" + invitations[0]["id"] + "/accept", "POST")
        clients = request("/api/agencies/clients")
        assert len(clients) == 1
        rows = request(overview)
        assert rows == [{"organizationId": clients[0]["organizationId"], "reportState": "missing",
                         "reportCount": 0, "receivedCount": 0, "total": 0, "reviewed": 0, "posted": 0,
                         "analyzing": 0, "toReview": 0}], rows
        assert customer(overview) == []
        assert request(queue) == empty_queue
        assert customer(queue) == empty_queue
        exact = "/api/agencies/organizations/" + clients[0]["organizationId"] + "/documents?documentId=00000000-0000-0000-0000-000000000001"
        assert request(exact) == []
        original = "/api/agencies/organizations/" + clients[0]["organizationId"] + "/documents/00000000-0000-0000-0000-000000000001/original"
        request(original, status=404)
        customer(original, status=404)
        customer(exact, status=403)
        customer("/api/account/agency/revoke", "POST")
        request(exact, status=403)
        request(original, status=404)
        assert request(queue) == empty_queue
        assert request(overview) == []  # revocation takes effect immediately
        customer("/api/auth/logout", "POST")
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
