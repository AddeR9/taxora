"""Bounded wait for asynchronously written local Development login logs in CI.

Never print code values or read production logs. Authentication must still
complete through the actual API; a missing log entry fails the test.
"""
import re
import time


def wait_for_login_codes(log, email, timeout=5.0):
    pattern = re.compile(r"Taxora verification code for " + re.escape(email) + r": ([0-9]{6})(?![0-9])")
    deadline = time.monotonic() + timeout
    while True:
        matches = pattern.findall(log.read_text(encoding="utf-8", errors="replace"))
        if matches:
            return matches
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            raise AssertionError("No local Development login code written before timeout for synthetic test address")
        time.sleep(min(0.05, remaining))
