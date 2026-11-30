import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from getpass import getpass
from http.client import HTTPConnection, HTTPException, HTTPSConnection
import json
import os
import time
from urllib.parse import urlsplit


PROFILE = "/api/auth/me"
CONVERSATIONS = "/api/assistant/conversations"


def request(api, token, route):
    connection_type = HTTPSConnection if api.scheme == "https" else HTTPConnection
    connection = connection_type(api.hostname, api.port, timeout=10)
    try:
        connection.request(
            "GET",
            api.path.rstrip("/") + route,
            headers={"Authorization": f"Bearer {token}", "Accept": "application/json"},
        )
        response = connection.getresponse()
        body = response.read()
        if response.status != 429:
            return response.status

        problem = json.loads(body)
        if (
            response.getheader("Retry-After") != "1"
            or not isinstance(problem, dict)
            or problem.get("code") != "system.too_many_requests"
        ):
            raise ValueError(f"{route} returned 429 without the expected Retry-After and error code")
        return response.status
    finally:
        connection.close()


def main():
    parser = argparse.ArgumentParser(
        description="Smoke-test the signed-in Redis token bucket with a test account idle for 60 seconds."
    )
    parser.add_argument("url", nargs="?", default="http://localhost:5191", help="API base URL")
    args = parser.parse_args()
    api = urlsplit(args.url)
    if api.scheme not in {"http", "https"} or not api.hostname or api.username or api.query or api.fragment:
        parser.error("Provide an HTTP or HTTPS API base URL")

    token = os.getenv("APCS_ACCESS_TOKEN") or getpass("Access token for a test Seller or Admin: ")
    token = token.strip()
    if not token:
        parser.error("A test account access token is required")

    try:
        start = time.monotonic()
        for route in (PROFILE, CONVERSATIONS):
            status = request(api, token, route)
            if status != 200:
                raise ValueError(f"Preflight {route} expected 200, received {status}")

        routes = [PROFILE, CONVERSATIONS] * 38
        with ThreadPoolExecutor(max_workers=12) as pool:
            results = Counter(pool.map(lambda route: request(api, token, route), routes))
        elapsed = time.monotonic() - start
        allowed = results[200] + 2
        print(f"Requests in {elapsed:.2f}s: {allowed} allowed including preflight, {results[429]} rate limited.")

        if set(results) != {200, 429}:
            raise ValueError(f"Expected both 200 and 429 during the burst, received {dict(results)}")
        if not 60 <= allowed <= 60 + int(elapsed):
            raise ValueError(
                f"Expected 60–{60 + int(elapsed)} allowed requests including preflight, received {allowed}. "
                "Leave the test account idle for 60 seconds before retrying."
            )

        time.sleep(1.05)
        recovered = request(api, token, CONVERSATIONS)
        if recovered != 200:
            raise ValueError(f"Expected a request to pass after refill, received {recovered}")
    except (HTTPException, OSError, ValueError) as error:
        parser.exit(1, f"FAIL: {error}\n")

    print("PASS: the authenticated API throttled the burst and allowed a request after refill.")


if __name__ == "__main__":
    main()
