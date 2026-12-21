# Workflow Run Effects — E2E report (2026-11-21)

opencode `deepseek-v4.1-flash-free#high` ran A–H2 and took the screenshots, then stopped with "Free usage limit reached"
before writing this report. Results below were checked by Claude against the screenshots in `screenshots/`, the BE log
and curl runs.

| Case | Result | Evidence |
|---|---|---|
| A1 | PASS | `A1.png`: toolbar "Hiệu ứng" switch with sparkles icon, checked |
| A2 | NOT VERIFIED | opencode did not record it before the quota stop |
| A3 | NOT VERIFIED | console shows motion's "Reduced Motion enabled" warning once (emulation attempted), no recorded result |
| B1 | PASS | `B1.png`/`C2.png`: edge leaves the bottom handle dot, enters the top handle dot, no arrowhead |
| B2 | PASS | `B2.png`: Etsy POD pipeline renders all edges |
| C1 | PASS | `C1-during-*.png`: camera zoomed on Listing content, node glow, HUD "Bước 1/2 · Listing content", preview card "ĐANG VIẾT" filling title + description live |
| C2 | PASS | `C2.png`: camera zoomed out, edge green, preview "XONG" with 13/13 tags, Product input "XONG" |
| C3 | PASS | `C3.png` |
| D1 | PASS | `D1.png`: Simple mode, no HUD, no preview card, grey edge |
| E1 | PASS | `E1.png` (reused listing shown at once) |
| F1 | PASS | `F1.png`: after dragging, "Theo dõi lần chạy" button bottom-centre |
| G1 | PASS | no cookie → `401` |
| G2 | PASS | reused listing → events `done`, `end`; 2 `id:` lines; run POST `202` |
| G3 | PASS | resume with the `end` id → 0 bytes, closed in 19 ms |
| H1 | NOT VERIFIED | opencode dragged/connected nodes (log) but recorded no result |
| H2 | PASS | console: only 401 on `/api/auth/me` before login and Next's smooth-scroll warning; no React errors |
| H3 | NOT RUN | quota stop |

## Notes

- Title streamed in `C1` ("Cat mug featuring a charming retro feline design") differs from the saved one in `C2` ("Cat Mug
  with a Retro Cat Design"). Not a bug: BE log shows `gemini-3.5-flash` → 503 after 25 s, `flash-lite` attempt 1 broke
  mid-stream, attempt 2 succeeded; the FE cleared the text on `reset`.
- Earlier curl smoke test (fresh listing): `start`, `reset`, 13 × `delta`, `done`, `end`.

## UX issues seen

1. HUD shows `0%` the whole time the listing streams (the listing step reports no progress).
2. The React Flow minimap (bottom-right) covers the lower part of the preview card (`C2.png`, `F1.png`).
3. During a listing-only run the stream happens inside the Run request, before the run exists, so Product input still looks
   idle and is dimmed (`C1-during-2.png`) although it is effectively done.

## Gemini usage

- Fresh listings: Retro Cat Mug R2 (opencode) + 1 Claude smoke test; others reused.
