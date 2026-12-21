# 03 — Thay đổi code FE (`CAPSTONE_FE`, nhánh `chore/devops-deploy`)

Tuân thủ `CAPSTONE_FE/AGENTS.md` + `rules/`. Dùng `/home/nhat/.nvm/versions/node/v22.20.0/bin/pnpm`. Chỉ lint file đã sửa.

## F1. Dockerfile — `Dockerfile` ở root FE

- Base `node:22-bookworm-slim`, `corepack enable && corepack prepare pnpm@10.28.0 --activate`.
- Stage `deps`: copy `package.json`, `pnpm-lock.yaml`, `.npmrc`, **`packages/`** (dependency `file:packages/video-composition`) → `pnpm install --frozen-lockfile`.
- Stage `build`: `ARG NEXT_PUBLIC_API_BASE_URL NEXT_PUBLIC_GOOGLE_CLIENT_ID NEXT_PUBLIC_SITE_URL GOOGLE_ANALYTICS_MEASUREMENT_ID` → `ENV` tương ứng + `BUILD_STANDALONE=true NEXT_TELEMETRY_DISABLED=1` → `pnpm build`.
- Stage `runner`: copy `.next/standalone`, `.next/static` → `.next/static`, `public/`; `USER node`; `ENV PORT=3000 HOSTNAME=0.0.0.0`; `CMD ["node", "server.js"]`.
- Kiểm chứng: `docker build --build-arg NEXT_PUBLIC_API_BASE_URL=https://example.test ... -t apcs-fe:local .` thành công, `docker run -p 3000:3000` mở được landing.

## F2. `.dockerignore`

Thêm `.env`, `.env.*`, `!.env.example`, `e2e/`, `playwright-report/`, `test-results/`. (Hiện chỉ chặn `.env*.local` → `.env` của dev có thể lọt vào bundle.)

## F3. `NEXT_PUBLIC_SITE_URL`

- `src/constants/site.ts:5`: `baseUrl: process.env.NEXT_PUBLIC_SITE_URL ?? "http://localhost:3000"` (bỏ `https://example.com`).
- Thêm vào `.env.example`. Ảnh hưởng `metadataBase`, canonical/OG (`src/data/metadata.ts`), `robots.ts`, sitemap — không cần sửa các file đó.

## F4. Ảnh Cloudinary qua `next/image`

- `next.config.ts`: `images.remotePatterns: [{ protocol: "https", hostname: "res.cloudinary.com" }]`.
- Sửa 3 chỗ đang lỗi: `design-template-card.tsx:40-43`, `design-template-detail-dialog.tsx:88-91`, `design-template-editor.tsx:485-488` — sau F4 chúng chạy được qua optimizer; kiểm tra lại thực tế.

## F5. Không cần đổi

- `src/api/client.ts`: `NEXT_PUBLIC_API_BASE_URL=https://<domain>` (cùng origin, path `/api/...`) — không sửa code.
- `src/api/session.ts` (SSR `/api/auth/me`): container `fe` gọi `https://<domain>` → compose thêm `extra_hosts: ["<domain>:host-gateway"]` để đi thẳng vào Caddy trên host (xem `04`).
- SignalR `${base}/hubs/*`, SSE assistant: chạy qua Caddy (flush_interval -1).

## Kiểm chứng FE

- [ ] `pnpm exec eslint <files sửa> --max-warnings=0`, `pnpm exec tsc --noEmit`, `pnpm test`, `pnpm build` xanh.
- [ ] Trên domain: view-source có canonical = `https://<domain>/...`; ảnh design template hiển thị; đã login vào `/` thì bị redirect đúng (chứng minh SSR thấy cookie).
