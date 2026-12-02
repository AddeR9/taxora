"""Synthetic admin authentication integration checks; local CI only."""
import base64, hashlib, hmac, http.cookiejar, json, pathlib, re, struct, sys, time
import urllib.error, urllib.request
from development_login_log import wait_for_login_codes

base = "http://127.0.0.1:5080"
log = pathlib.Path(sys.argv[1])
secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ" # public RFC test key; never used outside isolated CI
def client():
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
    def request(path, method="GET", data=None, status=200, csrf=True):
        headers = {}
        if method != "GET":
            headers["Content-Type"] = "application/json"
            if csrf: headers["X-Taxora-CSRF"] = request("/api/auth/csrf")["token"]
        req = urllib.request.Request(base + path, data=json.dumps(data or {}).encode() if method!="GET" else None, method=method, headers=headers)
        try:
            with opener.open(req) as r: actual, body = r.status, r.read()
        except urllib.error.HTTPError as r: actual, body = r.code, r.read()
        assert actual == status, (path, actual, status)
        return json.loads(body) if body else None
    return request
def login(email):
    r=client()
    started=r("/api/auth/email/start","POST",{"email":email})
    assert started["sent"] is True
    matches=wait_for_login_codes(log,email)
    assert len(matches)==1, "Expected exactly one code for the synthetic login"
    r("/api/auth/email/verify","POST",{"email":email,"code":matches[-1]})
    return r
def otp(key=secret):
    digest=hmac.new(base64.b32decode(key),struct.pack(">Q",int(time.time())//30),hashlib.sha1).digest()
    off=digest[-1]&15
    return f"{(struct.unpack('>I',digest[off:off+4])[0]&0x7fffffff)%1000000:06}"
session="/api/admin/session"
queue="/api/admin/exceptions"
client()(session,status=401)
ordinary=login("admin-ordinary-ci@example.test")
assert ordinary(session)=={"eligible":False,"role":None,"freshEmail":True,"enrollmentAvailable":False,"enrollmentStatus":"not_assigned"}
ordinary(queue,status=403)
missing=queue+"/a8100000-0000-4000-8000-000000000099"
ordinary(missing,status=403)
ordinary(missing+"/original",status=403)
ordinary(missing+"/correct","POST",{},status=403)
ordinary("/api/admin/corrections",status=403)
ordinary("/api/admin/documents",status=403)
ordinary("/api/admin/documents/a8100000-0000-4000-8000-000000000099",status=403)
ordinary("/api/admin/documents/a8100000-0000-4000-8000-000000000099/retry","POST",{},status=403)
ordinary(session,"POST",{"code":otp()},status=403)
for role in ["support","superadmin"]:
    r=login(f"admin-{role}-ci@example.test")
    assert r(session)=={"eligible":True,"role":None,"freshEmail":True,"enrollmentAvailable":False,"enrollmentStatus":"enrolled"}
    r(queue,status=403)
    r(missing,status=403)
    r(missing+"/original",status=403)
    r(session,"POST",{"code":otp()},status=400,csrf=False)
    r(session,"POST",{"code":"invalid"},status=400)
    code=otp()
    assert r(session,"POST",{"code":code})["role"]==role
    assert r(session)["role"]==role
    r(queue)
    r(missing,status=404)
    r(missing+"/original",status=404)
    r("/api/admin/corrections",status=200 if role=="superadmin" else 403)
    r(missing+"/correct","POST",{},status=400 if role=="superadmin" else 403)
    for endpoint in ["overview","organizations","agencies","documents"]:
        r("/api/admin/"+endpoint,status=200 if role=="superadmin" else 403)
    r("/api/admin/documents/a8100000-0000-4000-8000-000000000099",status=404 if role=="superadmin" else 403)
    r("/api/admin/documents/a8100000-0000-4000-8000-000000000099/original",status=404 if role=="superadmin" else 403)
    r("/api/admin/documents/a8100000-0000-4000-8000-000000000099/retry","POST",{},status=400 if role=="superadmin" else 403)
    r(session,"POST",{"code":code},status=400)
    r("/api/auth/logout","POST")
    r(queue,status=401)
r=login("admin-enroll-ci@example.test")
assert r(session)=={"eligible":False,"role":None,"freshEmail":True,"enrollmentAvailable":True,"enrollmentStatus":"ready"}
r(queue,status=403)
r(session+"/enroll/start","POST",{"token":"wrong"},status=403)
pending=r(session+"/enroll/start","POST",{"token":"ci-only-enrollment-token-not-for-production-12345"})
assert len(pending["secret"])==32 and pending["ticket"]
r(session+"/enroll/confirm","POST",{"ticket":pending["ticket"],"code":"invalid"},status=400)
assert r(session+"/enroll/confirm","POST",{"ticket":pending["ticket"],"code":otp(pending["secret"])})["role"]=="support"
assert r(session)["eligible"] and not r(session)["enrollmentAvailable"]
r(queue)
r(session+"/enroll/start","POST",{"token":"ci-only-enrollment-token-not-for-production-12345"},status=403)
r("/api/auth/logout","POST")
r(queue,status=401)
cooldown = client()
email = "email-cooldown-ci@example.test"
first = cooldown("/api/auth/email/start","POST",{"email":email})
assert first["sent"] is True and first["retryAfterSeconds"] == 60
blocked = cooldown("/api/auth/email/start","POST",{"email":email},status=429)
assert blocked["sent"] is False and 1 <= blocked["retryAfterSeconds"] <= 60
matches=wait_for_login_codes(log,email)
assert len(matches) == 1, "Cooldown must not issue a second code"
cooldown("/api/auth/email/verify","POST",{"email":email,"code":matches[0]})
cooldown("/api/auth/logout","POST")
print("Admin authentication, enrollment and email cooldown API checks passed")
