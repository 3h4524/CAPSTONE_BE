# Workflow Run Effects — E2E test cases

You are the **tester**. Run the cases below against the local stack, in order, and write the results to
`~/fpt/plans/workflow-run-effects/e2e-report.md` (format at the end). Reply language for the report: Vietnamese is fine,
keep evidence (DOM values, network rows, event lists) verbatim.

## Hard rules

- Only test. **Never edit code** in `~/fpt/CAPSTONE_FE` or `~/fpt/CAPSTONE_BE`, never commit, push, or switch branches.
- Never read or print `.env` / `be-local.env` files, cookies, tokens or API keys. Cookie jars live in files and are never `cat`-ed.
- Gemini quota is tiny (free tier). **At most 4 runs that generate a NEW listing** in the whole session (cases C1, D1 and
  at most 2 retries). A product whose listing already exists is reused without calling Gemini (case E1) — that is free.
- Do not change expectations to fit results. Record PASS / FAIL / FLAKY / BLOCKED with real evidence.
- If a server is down, restart it with the scripts below and note it in the report. Kill processes by exact PID only
  (`ps -eo pid,args | grep ...`), never `pkill -f` broad patterns.

## Environment (already running)

| What | Value |
|---|---|
| FE | http://localhost:3001 (log `~/fpt/.local-db/logs/fe-run-effects.log`, restart `~/fpt/.local-db/run-fe.sh`) |
| BE | http://localhost:5291 (log `~/fpt/.local-db/logs/be-run-effects.log`, restart `~/fpt/.local-db/run-be.sh`) |
| DB / Redis | docker `apcs-local-pg` (5433, db `apcs`), `apcs-redis` (6379) |
| Seller login | `seller.guide@example.com` / `Test@12345` |
| Workflow | **Listing live test** — id `e256452b-4f45-46c1-b3f3-4a14317d50a3`, nodes *Product input → Listing content* |
| Batch | **Run Effects E2E** — id `c5dbf5dc-0c0d-4167-a94a-3c0939b1b8cf` |
| Product A | *Watercolor Tabby Mug* `e6e56177-6137-4745-bd76-22feca25d1b3` — **already has a listing** (reused, no Gemini) |
| Product B | *Sleepy Cat Coffee Mug* `ab3a60ec-4219-4efc-b752-5aff8bc6b590` — no listing yet (fresh stream) |

Open the editor at `http://localhost:3001/workflows?id=e256452b-4f45-46c1-b3f3-4a14317d50a3` after logging in at `/login`.
Use the Playwright MCP browser at a desktop size (1440×900).

Need another fresh product (only if a fresh-stream case must be retried)? Create one with curl, never printing the jar:

```bash
mkdir -p /tmp/run-effects-e2e && J=/tmp/run-effects-e2e/cookies.txt
curl -s -c $J -X POST http://localhost:5291/api/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"seller.guide@example.com","password":"Test@12345"}' -o /dev/null -w "%{http_code}\n"
curl -s -b $J -X POST http://localhost:5291/api/batches/c5dbf5dc-0c0d-4167-a94a-3c0939b1b8cf/products \
  -H 'Content-Type: application/json' \
  -d '{"name":"Retro Cat Mug R2","productType":"mug","niche":"cat lovers","keywords":["cat mug","retro cat"],"productDescription":"11oz mug with a retro cat","sourceNotes":null}'
```

The Product input node's product is chosen in its settings (select the node → node settings panel → *Product*). The
toolbar **Run** refuses an unsaved workflow, so press **Save** after changing the product.

## What the feature is (so you know what to look for)

- Toolbar has a switch with a sparkles icon labelled **Effects** (EN) / **Hiệu ứng** (VI). On = "Effects mode", off = "Simple
  mode". The choice is stored in `localStorage["apcs.workflows.run-effects"]` (`"on"`/`"off"`).
- Edges are curves from the **bottom handle dot** of the source node to the **top handle dot** of the target, with **no
  arrowhead**.
- In Effects mode while a run is active:
  - the camera zooms to the running node (React Flow viewport scale up to **1.5**), then zooms out to the whole graph
    (scale ≤ 1) when the run ends;
  - idle nodes are dimmed (`opacity-40 grayscale` on the node wrapper), the running node glows (`animate-wf-run-glow`);
  - a HUD pill appears top-centre: "Step x of y · <node> · NN%" (VI "Bước x/y"), green "All steps done" at the end, hidden
    ~4 s later;
  - beside **Listing content** a preview card (`aside`) titled "Listing content" fills **Title**, **Tags n/13** and
    **Description** live as Gemini streams, status "Writing" → "Done";
  - when a source node finishes, a green dot travels along the edge and the edge turns green (`stroke: var(--wf-process)`);
  - dragging/scrolling the canvas pauses the camera and shows a **Follow run** / **Theo dõi lần chạy** button.
- In Simple mode none of the above (no HUD, no preview card, no camera move); the edge into a running node is dashed and
  animated (class `animated` on the edge).
- Network: before `POST /api/workflows/{id}/runs`, the page opens `GET /api/listing-streams/{uuid}`; the POST body carries
  `"listingStreamId": "<same uuid>"`.

Useful DOM reads (via `browser_evaluate`):

```js
document.querySelector('.react-flow__viewport').style.transform          // camera
[...document.querySelectorAll('.react-flow__edge-path')].map(p => [p.getAttribute('d'), p.style.stroke, p.getAttribute('marker-end')])
document.querySelector('aside')?.innerText                                 // preview card text
localStorage.getItem('apcs.workflows.run-effects')
```

## Cases

### A — Toolbar switch

- **A1** Switch visible in the toolbar with the label and a sparkles icon; default checked on a fresh profile
  (`localStorage` key absent). Screenshot `A1.png`.
- **A2** Turn it off → key becomes `"off"`; reload → switch still off. Turn on → `"on"`; reload → still on.
- **A3** (optional) Emulate `prefers-reduced-motion: reduce` if your browser tool can; expected: switch disabled and
  unchecked, tooltip says effects are off because of reduced motion. If the tool cannot emulate, mark BLOCKED.

### B — Edge shape (no run needed)

- **B1** On *Listing live test*: the edge path starts at the centre of Product input's bottom handle and ends at the centre
  of Listing content's top handle (compare `d` start/end with the handles' `getBoundingClientRect()` centres converted
  with the viewport transform, tolerance ≤ 3 px in flow units), and has no `marker-end`. Screenshot `B1.png`.
- **B2** Open workflow **Etsy POD pipeline** (9 nodes): every edge renders, none has `marker-end`, no console errors.
  Screenshot `B2.png`.

### C — Effects run with a fresh listing (Product B)

- **C1** Effects on. Set Product input → *Sleepy Cat Coffee Mug*, Save, then Run. While it runs, take at least **3**
  snapshots ~1 s apart of: viewport transform, preview card text, HUD text, Listing content node classes. Expected:
  - network: `GET /api/listing-streams/<uuid>` started before the `POST .../runs`, and the POST body has the same
    `listingStreamId`;
  - preview card appears beside Listing content; title/tags/description text **grows** between snapshots; status
    "Writing"; tag counter rises toward 13;
  - viewport scale > 1 while the listing is written (camera zoomed on the node);
  - HUD visible with "Step … of …" and the node name.
- **C2** After the run completes: preview card keeps showing the final listing (status "Done") beside Listing content
  (it stays until the next Run or a page reload);
  HUD turns green "All steps done" 100 % then disappears within ~5 s; viewport scale ≤ 1 (zoomed out); the edge stroke is
  `var(--wf-process)` (green). Screenshots `C1-*.png` (during) and `C2.png` (after).
- **C3** The node settings panel (Listing content) shows the same title as the preview's final title.

### D — Simple mode run

- **D1** Switch Effects off. Create or reuse a product **without** a listing only if you still have Gemini budget;
  otherwise use Product A (reused). Run. Expected: no HUD, no preview `aside`, viewport transform identical before vs
  after the run (no camera move), no dimmed/glowing classes. Screenshot `D1.png`.

### E — Reused listing in Effects mode (free)

- **E1** Effects on, Product A, Save, Run. Expected: the stream sends only `done` + `end`; preview card shows the full
  listing at once (no typing), status "Done". Screenshot `E1.png`.

### F — Follow pause

- **F1** During an Effects run that streams (reuse C1 if you can act fast, otherwise mark FLAKY), drag the canvas.
  Expected: the **Follow run** button appears bottom-centre; clicking it recentres the camera on the running node and the
  button disappears.

### G — Stream endpoint contract (curl)

Use the cookie jar from the curl snippet above.

- **G1** Without cookies: `curl -s -o /dev/null -w "%{http_code}" http://localhost:5291/api/listing-streams/<new uuid>` →
  `401`.
- **G2** With cookies, open the stream in the background, then start a run of *Listing live test* with Product A via
  `POST /api/workflows/e256452b-4f45-46c1-b3f3-4a14317d50a3/runs` body
  `{"expectedWorkflowRevision": <current revision>, "idempotencyKey": "<uuid>", "listingStreamId": "<same uuid>"}`
  (get the revision from `GET /api/workflows/e256452b-4f45-46c1-b3f3-4a14317d50a3`; the workflow must be saved with
  Product A). Expected event names in order: `done`, `end` (reused listing); every event has an `id:` line; the stream
  closes after `end`.
- **G3** Re-open the same stream with header `Last-Event-ID: <id of end>` → closes immediately with no events.

### H — Regression

- **H1** When no run is active: nodes can be dragged, a new edge can be connected and deleted, undo works.
- **H2** Browser console: no errors or React warnings from the workflow page during A–F (list any you see).
- **H3** Switch the app to dark theme (user menu/theme toggle) and take `H3.png` of the canvas with an edge and the
  toolbar switch; text and edges must stay visible.

## Report format (`e2e-report.md`)

```
# Workflow Run Effects — E2E report (<date>, model <model>)

| Case | Result | Evidence (short) |
|---|---|---|
| A1 | PASS | switch checked, key absent |
...

## Details
### C1
- network: ...
- snapshot 1: transform=..., aside="...", hud="..."
...

## Bugs found
1. <case> — what happened vs expected, exact values, screenshot name

## Gemini usage
- fresh listings generated: N (products ...)
```

Screenshots go to `~/fpt/plans/workflow-run-effects/screenshots/`.
