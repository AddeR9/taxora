"""Exercise real cookie/CSRF login and profile gate against local CI API only."""
import http.cookiejar
import json
import pathlib
import re
import sys
import time
import urllib.error
import urllib.request
from development_login_log import wait_for_login_codes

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
    started = request("/api/auth/email/start", "POST", {"email": email})
    assert started["sent"] is True
    codes = wait_for_login_codes(LOG, email)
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
    assert request("/api/agencies/notifications", status=403)["code"] == "profile_incomplete"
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
        request("/api/business-loans", status=403)
        request("/api/business-loans/" + registered_loan["id"] + "/history", status=403)
        request("/api/business-vehicles", status=403)
        request("/api/bank-import/accounts", status=403)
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
        notices = "/api/agencies/notifications"
        assert request(notices)["rows"] == []
        request(notices + "?page=-1", status=400)
        firms = request("/api/agencies/mine")
        if not firms:
            request("/api/agencies/create", "POST", {"name": "Testbyrå", "organizationNumber": "556016-0680"})
            firms = request("/api/agencies/mine")
        assert request(notices + "/preferences") == {"requests": True, "reports": True, "documents": False}
        prefs = {"requests": False, "reports": True, "documents": True}
        assert request(notices + "/preferences", "POST", prefs) == prefs
        assert request(notices + "/preferences") == prefs
        customer_email = "monthly-overview-customer@example.test"
        customer = session(customer_email)
        customer("/api/account/profile?portal=taxi", "PUT", data)
        assert customer("/api/business-loans") == []
        customer("/api/business-loans/" + registered_loan["id"] + "/history", status=404)
        assert customer("/api/business-vehicles") == []
        assert customer("/api/bank-import/accounts") == []
        customer("/api/bank-import/accounts/" + bank_account["id"] + "/batches", status=404)
        customer("/api/bank-import/batches/" + bank_batch["id"] + "/transactions", status=404)
        customer("/api/bank-import/batches", "POST", bank_payload, status=404)
        customer(review_path,"PUT",{"rows":[choice],"confirmed":True},status=404)
        assert customer(manual_path)==[]
        customer(manual_path,"POST",manual_payload,status=409)
        customer("/api/business-loans/" + registered_loan["id"] + "/archive", "PUT", {"revision": registered_loan["revision"], "confirmed": True}, status=404)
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
        # An incoming email-addressed request generates a durable account-specific notification.
        customer(notices + "/preferences", status=403)
        customer("/api/account/agency/invite-email", "POST", {"email": email})
        for _ in range(80):
            feed = request(notices + "?unread=true")
            if feed["rows"]:
                break
            time.sleep(1)
        assert feed["unreadCount"] == 1 and len(feed["rows"]) == 1, feed
        notice = feed["rows"][0]
        assert notice["kind"] == "request" and notice["count"] == 1
        other = customer(notices)
        assert other["rows"] == [] and other["unreadCount"] == 0
        assert customer(notices + "/read", "POST", {"groupKey": notice["groupKey"], "through": feed["through"]})["count"] == 0
        assert request(notices + "/read", "POST", {"through": feed["through"]})["count"] == 1
        assert request(notices + "?unread=true")["unreadCount"] == 0
        history = request(notices + "?unread=false")
        assert len(history["rows"]) == 1 and history["rows"][0]["unreadCount"] == 0
        assert request(notices + "/read", "POST", {"through": history["through"]})["count"] == 0
        customer("/api/account/agency/revoke", "POST")
        assert request(notices + "?unread=false")["rows"] == []
        customer("/api/auth/logout", "POST")
    else:
        bank_path = "/api/bank-import"
        assert request(bank_path + "/accounts") == []
        bank_account = request(bank_path + "/accounts", "POST", {"label":"Testkonto","kind":"mixed","confirmed":True})
        bank_payload = {"accountId":bank_account["id"],"periodStart":"2025-01-01","periodEnd":"2025-01-31","confirmed":True,
                        "csv":"date;description;amount\n2025-01-03;Glimra;-199\n2025-01-03;Glimra;-199\n2025-01-04;ICA;-100"}
        request(bank_path + "/batches", "POST", {**bank_payload, "confirmed":False}, status=400)
        request(bank_path + "/batches", "POST", {**bank_payload, "csv":"bad header"}, status=400)
        bank_batch = request(bank_path + "/batches", "POST", bank_payload)
        assert bank_batch["rowCount"] == 3 and not bank_batch["alreadyImported"]
        duplicate = request(bank_path + "/batches", "POST", bank_payload)
        assert duplicate["id"] == bank_batch["id"] and duplicate["alreadyImported"]
        request(bank_path + "/batches", "POST", {**bank_payload,"csv":"date;description;amount\n2025-01-05;Glimra;-200"}, status=409)
        batches = request(bank_path + "/accounts/" + bank_account["id"] + "/batches")
        assert len(batches) == 1
        transactions = request(bank_path + "/batches/" + bank_batch["id"] + "/transactions")
        assert len(transactions) == 3 and transactions[0]["id"] != transactions[1]["id"]
        assert transactions[0]["suggestion"]["category"] == "car_wash" and transactions[2]["suggestion"]["queue"] == "likely_private"
        review_path = bank_path + "/batches/" + bank_batch["id"] + "/reviews"
        choice = {"transactionId":transactions[0]["id"],"version":0,"decision":"business","category":"car_wash","businessAmount":199}
        request(review_path,"PUT",{"rows":[choice],"confirmed":True})
        request(review_path,"PUT",{"rows":[choice],"confirmed":True},status=409)
        updated_rows = request(bank_path + "/batches/" + bank_batch["id"] + "/transactions")
        assert updated_rows[0]["review"]["decision"]=="business" and updated_rows[0]["review"]["version"]==1
        request(review_path,"PUT",{"rows":[{**choice,"version":1,"decision":"unreviewed","category":None,"businessAmount":None}],"confirmed":True})
        assert request(bank_path + "/batches/" + bank_batch["id"] + "/transactions")[0]["review"]["decision"]=="unreviewed"
        month_path=bank_path + "/costs/2025-01"
        month_rows=request(month_path)
        assert len(month_rows)==3
        assert all(r["documentMatch"]["state"]=="none" and r["documentMatch"]["documentId"] is None for r in month_rows)
        assert request(bank_path+"/cost-months")==[{"month":"2025-01","transactionCount":3,"confirmedCount":0,"confirmedAmount":0,"linkedCount":0,"linkedAmount":0,"banks":[{"bankSource":"unknown","transactionCount":3,"confirmedCount":0,"confirmedAmount":0,"linkedCount":0,"linkedAmount":0}]}]
        bulk=[{**choice,"version":2},{**choice,"transactionId":transactions[1]["id"]}]
        request(month_path+"/reviews","PUT",{"rows":bulk,"confirmed":True})
        summary=request(bank_path+"/cost-months")[0]
        assert summary["confirmedCount"]==2 and summary["confirmedAmount"]==398 and summary["linkedCount"]==0
        assert summary["banks"]==[{"bankSource":"unknown","transactionCount":3,"confirmedCount":2,"confirmedAmount":398,"linkedCount":0,"linkedAmount":0}]
        fake_link={"transactionId":transactions[0]["id"],"reviewVersion":3,"documentId":"00000000-0000-4000-8000-000000000001","documentRevision":"00000000-0000-4000-8000-000000000002"}
        request(month_path+"/links","PUT",{"links":[fake_link],"confirmed":False},status=400)
        request(month_path+"/links","PUT",{"links":[fake_link],"confirmed":True},status=409)
        request(bank_path+"/links/release","PUT",{"linkId":fake_link["documentId"],"confirmed":True},status=404)
        request(month_path+"/reviews","PUT",{"rows":bulk,"confirmed":True},status=409)
        request(month_path+"/reviews","PUT",{"rows":[{**choice,"version":3,"decision":"private","category":None,"businessAmount":0}],"confirmed":True})
        assert request(bank_path+"/cost-months")[0]["confirmedAmount"]==199
        request(bank_path+"/costs/2025-02/reviews","PUT",{"rows":[{**choice,"version":4}],"confirmed":True},status=404)
        request(month_path+"/reviews","PUT",{"rows":[{**choice,"version":4,"decision":"unreviewed","category":None,"businessAmount":None}],"confirmed":True})
        assert request(bank_path+"/cost-months")[0]["confirmedCount"]==1
        manual_path=bank_path + "/manual-expenses"
        manual_payload={"id":"83111111-1111-4111-8111-111111111111","expenseDate":"2025-01-03","merchant":"Testverkstad","amount":800,"category":"tyres","payment":"cash","confirmed":True}
        request(manual_path,"POST",manual_payload)
        assert request(manual_path,"POST",manual_payload)["id"]==manual_payload["id"]
        assert len(request(manual_path))==1
        vehicle_path = "/api/business-vehicles"
        assert request(vehicle_path) == []
        request(vehicle_path, "POST", {"registration":"ABC12D","model":"Testbil","confirmed":False}, status=400)
        request(vehicle_path, "POST", {"registration":"invalid","confirmed":True}, status=400)
        vehicle = request(vehicle_path, "POST", {"registration":"abc 12d","model":"Testbil","confirmed":True})
        assert vehicle["registration"] == "ABC12D"
        assert request(vehicle_path)[0]["id"] == vehicle["id"]
        request(vehicle_path, "POST", {"registration":"ABC12D","confirmed":True}, status=409)
        loan_path = "/api/business-loans"
        assert request(loan_path) == []
        loan_data = {"label": "Billån 1", "lender": "Test Finans", "referenceSuffix": "1234", "confirmed": True}
        request(loan_path, "POST", {**loan_data, "confirmed": False}, status=400)
        request(loan_path, "POST", {**loan_data, "referenceSuffix": "123456"}, status=400)
        registered_loan = request(loan_path, "POST", loan_data)
        assert registered_loan["label"] == "Billån 1" and registered_loan["referenceSuffix"] == "1234"
        loaded_loans = request(loan_path)
        assert len(loaded_loans) == 1
        assert all(loaded_loans[0][key] == registered_loan[key] for key in ["id","revision","label","lender","referenceSuffix","archivedAt"])
        request(loan_path, "POST", {**loan_data, "label": " BILLÅN 1 "}, status=409)
        history_path = loan_path + "/" + registered_loan["id"] + "/history"
        assert request(history_path) == {"notices": []}
        archive_path = loan_path + "/" + registered_loan["id"] + "/archive"
        request(archive_path, "PUT", {"revision": "00000000-0000-0000-0000-000000000001", "confirmed": True}, status=409)
        request(archive_path, "PUT", {"revision": registered_loan["revision"], "confirmed": False}, status=400)
        archived = request(archive_path, "PUT", {"revision": registered_loan["revision"], "confirmed": True})
        assert archived["archivedAt"] and archived["revision"] != registered_loan["revision"]
        assert request(history_path) == {"notices": []}
        loaded_loans = request(loan_path)
        assert len(loaded_loans) == 1 and loaded_loans[0]["archivedAt"]
        assert all(loaded_loans[0][key] == archived[key] for key in ["id","revision","label","lender","referenceSuffix"])
        request("/api/account/reporting-centers")
        assert request("/api/account/notifications") == []
        missing_id = "00000000-0000-0000-0000-000000000001"
        assert request("/api/account/notifications/read", "POST", [missing_id])["readAt"]
        request("/api/account/notifications/read", "POST", [missing_id] * 31, status=400)
        assert request("/api/account/notifications") == []
    request("/api/auth/logout", "POST")
    assert not request("/api/auth/me")["authenticated"]

print("Onboarding API checks passed")
