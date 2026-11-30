;(async () => {
  const api = location.hostname === "localhost" && location.port === "3000"
    ? "http://localhost:5191"
    : location.origin;
  const routes = ["/api/auth/me", "/api/assistant/conversations"];
  const call = async (route) => (await fetch(api + route, {
    credentials: "include",
    cache: "no-store",
    signal: AbortSignal.timeout(10000),
  })).status;

  const initial = await call(routes[0]);
  if (initial !== 200) throw new Error(`Session check returned HTTP ${initial}`);

  const requests = [];
  await new Promise((resolve) => {
    const timer = setInterval(() => {
      for (let index = 0; index < 6; index++) {
        const route = routes[requests.length % routes.length];
        requests.push(call(route).then(
          (status) => ({ route, status }),
          () => ({ route, status: "network error" }),
        ));
      }
      if (requests.length === 78) {
        clearInterval(timer);
        resolve();
      }
    }, 40);
  });

  const results = await Promise.all(requests);
  console.table(routes.map((route) => ({
    route,
    200: results.filter((result) => result.route === route && result.status === 200).length,
    429: results.filter((result) => result.route === route && result.status === 429).length,
    other: results.filter((result) => result.route === route && result.status !== 200 && result.status !== 429).length,
  })));

  await new Promise((resolve) => setTimeout(resolve, 1100));
  const recovered = await call(routes[1]);
  const passed = results.some(({ status }) => status === 200)
    && results.some(({ status }) => status === 429)
    && results.every(({ status }) => status === 200 || status === 429)
    && recovered === 200;
  console.log(`${passed ? "PASS" : "FAIL"} · Refill check returned HTTP ${recovered}`);
})().catch((error) => console.error("Rate limit test failed:", error));
