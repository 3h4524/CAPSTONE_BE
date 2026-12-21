---
name: nextjs-seo-ssr
description: SEO and SSR/data-fetching standard for Next.js App Router projects — metadata kernel, JSON-LD, sitemap/robots/manifest, OG image generation, server-component-first data fetching, and required route files. Invoke when setting up a new project's SEO, adding metadata or structured data to a route, building sitemap/robots/OG images, or deciding how a page should fetch its data.
allowed-tools: Read, Write, Edit, Glob, Grep, Bash
---

# Next.js SEO & SSR Standard

> Extracted from `~/per/portfolio` (full-featured: i18n + CMS) and `~/per/landing-page-template`
> (the pruned, generic version). **The Baseline below is the default for every new project.** Only
> reach into Scale-up when the project genuinely needs it.

---

# Part 1 — Baseline (single-locale)

Reference: `~/per/landing-page-template`, `~/per/cokhi-example`.

## 1. Metadata kernel — `src/data/metadata.ts`

One module, three exports. Every route composes from these; no route hand-builds a `Metadata`
object from scratch.

```ts
export const getAbsoluteUrl = (pathname: string, origin: string = SITE_CONFIG.baseUrl) =>
  new URL(pathname, origin).toString();

export const getSiteMetadata = (): Metadata => { … };

export const getPageMetadata = ({ title, description, pathname }: {
  title: string; description: string; pathname: string;
}): Metadata => ({
  title,
  description,
  alternates: { canonical: getAbsoluteUrl(pathname) },
  openGraph: { title, description, url: getAbsoluteUrl(pathname) },
  twitter: { title, description },
});
```

`getSiteMetadata()` must set all of:

| Field | Value |
|-------|-------|
| `metadataBase` | `new URL(SITE_CONFIG.baseUrl)` — without it every relative OG URL breaks |
| `title` | `{ default: SITE_CONFIG.name, template: "%s \| " + SITE_CONFIG.name }` |
| `applicationName`, `generator`, `referrer` | name, `"Next.js"`, `"origin-when-cross-origin"` |
| `authors` / `creator` / `publisher` | from `SITE_CONFIG` / `GENERAL_INFO` |
| `formatDetection` | `{ email: false, address: false, telephone: false }` — stops iOS auto-linking |
| `robots` | `index`/`follow` true + `googleBot: { "max-image-preview": "large", "max-snippet": -1, "max-video-preview": -1 }` |
| `alternates.canonical` | `getAbsoluteUrl("/")` |
| `openGraph` | `images: [{ url: getAbsoluteUrl("/opengraph-image"), width: 1200, height: 630, alt }]`, `locale: SITE_CONFIG.ogLocale`, `type: "website"` |
| `twitter` | `card: "summary_large_image"` + same image |
| `appleWebApp` | `{ title, statusBarStyle: "default", capable: true }` |
| `icons` | `[{ url: "/icons/favicon.svg", type: "image/svg+xml" }]` |

`SITE_CONFIG.locale` is the bare tag (`"vi"`) used for `<html lang>` and `inLanguage`;
`SITE_CONFIG.ogLocale` is the OG form (`"vi_VN"`) used only for `openGraph.locale`. Add `ogLocale`
whenever the site is not English.

### Where each form is consumed

| Route kind | Pattern |
|------------|---------|
| Root layout | `export const metadata: Metadata = getSiteMetadata();` |
| Static page | `export const metadata = getPageMetadata({ title, description, pathname: ROUTES.contact });` |
| Dynamic page | `export async function generateMetadata({ params })` → look up the record, `return {}` when not found (the layout metadata then applies), otherwise `getPageMetadata({...})` |
| noindex page | static `metadata` with `robots: { index: false, follow: false }` — `not-found.tsx`, admin/studio layouts |

Never repeat `metadataBase` or the OG block in a leaf route; the root layout's `template` already
appends the site name, so pass a bare `title` string. Use `title: { absolute: "…" }` only when the
page must suppress the ` | Site Name` suffix.

## 2. JSON-LD — `src/components/seo/`

Pattern: **pure builder returns the values, a one-line component renders them.**

```tsx
// components/seo/json-ld-scripts.tsx
export const JsonLdScripts = ({ values }: { values: unknown[] }) => (
  <>
    {values.map((value, index) => (
      <script key={index} type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: JSON.stringify(value).replace(/</g, "\\u003c") }} />
    ))}
  </>
);
```

The `.replace(/</g, "\\u003c")` escape is mandatory — it is what stops a `</script>` inside CMS
content from breaking out of the tag.

Site-wide graph uses **stable `@id`s** so per-page structured data can cross-reference without
duplicating the entity:

```tsx
const websiteUrl = getAbsoluteUrl("/");
const organizationId = `${websiteUrl}#organization`;
const websiteId = `${websiteUrl}#website`;

// @graph: [
//   { "@type": "Organization", "@id": organizationId, name, url, email, sameAs: Object.values(GENERAL_INFO.socialLinks) },
//   { "@type": "WebSite", "@id": websiteId, name, url, inLanguage: SITE_CONFIG.locale, publisher: { "@id": organizationId } },
// ]
```

Mount `<OrganizationJsonLd />` inside `<head>` of the root layout. Per-page schema goes in the
page's `<main>` and references the site entities by `@id` — e.g. `cokhi-example`'s
`ServiceJsonLd` emits `@type: "Service"` with `provider: { "@id": organizationId }` and
`areaServed: "VN"`. Extend `OrganizationJsonLd` with `telephone`, `address` (`PostalAddress`), and
`hasCredential` when the business data exists.

## 3. Convention files — `src/app/`

Use the **native Next.js file conventions**, not hand-rolled route handlers.

- `sitemap.ts` → `MetadataRoute.Sitemap`. Build every URL through `getAbsoluteUrl(ROUTES.x)` and
  spread dynamic entries from the data module:
  ```ts
  ...SERVICES.map((s) => ({
    url: getAbsoluteUrl(ROUTES.service(s.slug)),
    lastModified, changeFrequency: "monthly" as const, priority: 0.8,
  })),
  ```
- `robots.ts` → `MetadataRoute.Robots`, `disallow: "/api/"`, `sitemap: ${baseUrl}/sitemap.xml`.
- `manifest.ts` → `MetadataRoute.Manifest`, `start_url: "/"`, `display: "standalone"`,
  `lang: SITE_CONFIG.locale`.

All three need `// eslint-disable-next-line import/no-default-export` above the function — the
shared eslint config bans default exports everywhere except the Next.js route filenames in its
allowlist, and `robots`/`manifest` are not in it.

## 4. OG / Twitter images

Use the **file convention**, one card component shared by both:

```tsx
// app/opengraph-image.tsx
export const size = { width: 1200, height: 630 };
export const contentType = "image/png";

// eslint-disable-next-line import/no-default-export
export default function Image() {
  return new ImageResponse(<OgImageCard />, size);
}
```
`app/twitter-image.tsx` is byte-identical. The card lives in `components/seo/og-image-card.tsx`.

Satori (`next/og`) rules — violating these fails `next build`, not just the image:
- **No SVG `<text>` nodes.** If your logo has decorative text, give it a prop
  (`<Logo withCodeAccents={false} />`) to omit them in the OG render.
- Every container needs an explicit `display: "flex"`. Inline `style` objects only — no Tailwind,
  no CSS variables.
- No relative asset URLs. Read the file with `node:fs/promises` and inline it as a
  `data:image/png;base64,…` URL (resize with `sharp` first if it's large).

## 5. Required route files

| File | Required | Notes |
|------|----------|-------|
| `app/layout.tsx` | always | `metadata`, `viewport`, `<html lang={SITE_CONFIG.locale}>`, JSON-LD in `<head>` |
| `app/not-found.tsx` | always | static `metadata` with `robots: { index: false, follow: false }` |
| `app/error.tsx` | always | `"use client"`, logs via `Log.error` in a `useEffect`, offers `reset()` |
| `app/global-error.tsx` | always | renders its own `<html>`/`<body>` |
| `loading.tsx` | per route that awaits data | skeleton with `aria-busy="true"`, `aria-hidden="true"` on decorative blocks, `animate-pulse motion-reduce:animate-none` |

`portfolio` is missing `error.tsx`/`global-error.tsx` — that is a gap, not the standard. Copy the
template's versions.

```ts
export const viewport: Viewport = {
  themeColor: [
    { media: "(prefers-color-scheme: light)", color: "white" },
    { media: "(prefers-color-scheme: dark)", color: "black" },
  ],
  width: "device-width",
  initialScale: 1,
};
```

## 6. SSR & data fetching

**Server components by default.** `"use client"` is only for forms, interactive overlays, and
components that own a mutation.

- An async server component **fetches its own data** rather than having it props-drilled from the
  page. Parallelise with `Promise.all` when it needs more than one source.
- Return `null` early when a section has no data — don't render an empty shell.
- Data access lives in `src/data/*` (static content) or `src/services/*` (remote). Any module that
  must never reach the client gets `import "server-only";` at the top.
- **One fetch chokepoint** holds the single `revalidate` constant, so caching policy is one edit,
  not N:
  ```ts
  export const REVALIDATE_SECONDS = IS_LOCAL_DEVELOPMENT ? 1 : 300;
  // client.fetch(query, params, IS_LOCAL_DEVELOPMENT
  //   ? { cache: "no-store" } : { next: { revalidate: REVALIDATE_SECONDS } })
  ```
- Prefer time-based ISR. Only add `revalidateTag` / `revalidatePath` when there is a real webhook to
  trigger it.
- Route segment config is a last resort: `dynamic = "force-dynamic"` belongs on feed/text route
  handlers, not on pages. Reach for `generateStaticParams` instead.
- Client fetching stays narrow — a route handler under `app/api/*` plus a TanStack Query hook, used
  only for genuine client interactions (load-more, form submit). Derive UI from the hook's
  `isPending`/`isError`/`error`; never shadow them with `useState`.

## 7. API route handlers

```ts
export async function POST(request: NextRequest) {
  const body = await request.json().catch(() => null);
  const parsed = XxxRequestSchema.safeParse(body);
  if (!parsed.success) {
    return NextResponse.json({ success: false, message: z.treeifyError(parsed.error) }, { status: 400 });
  }
  …
}
```

- Validate with zod `safeParse`; `.catch(() => null)` on `request.json()` so malformed bodies 400
  instead of 500.
- **Log-and-continue for secondary side effects.** A notification email that fails must not turn a
  successful submission into a 500 — log it with a prefix and still return `{ success: true }`.
- **Instantiate third-party clients lazily**, inside a getter that returns `null` when the env var
  is missing. `new Resend(undefined)` at module scope throws immediately and breaks `next build`'s
  page-data collection on a freshly cloned repo.
- File uploads: switch the route to `request.formData()`, validate size + MIME allowlist explicitly,
  and pass `Buffer.from(await file.arrayBuffer())` onward. The client hook then sends `FormData`
  with **no** `Content-Type` header.

## 8. Images, fonts, perf

- `next/image` everywhere; always pass an explicit `sizes`
  (`"(min-width: 1024px) 50vw, 100vw"`). Wrap the CMS/remote case in one component that centralises
  `sizes` + blur placeholder.
- `priority` only on the above-the-fold LCP candidate; pair it:
  `priority={priority} loading={priority ? undefined : "lazy"}`.
- `placeholder="blur"` with an LQIP `blurDataURL` when the source provides one.
- Fonts via `next/font`, `display: "swap"`, exposed as a CSS variable on `<body>`.
- Register remote hosts in `next.config.ts` `images.remotePatterns`.
- Gate analytics on the env var: `{process.env.GOOGLE_ANALYTICS_MEASUREMENT_ID && <GoogleAnalytics … />}`.

---

# Part 2 — Scale-up (only when the project needs it)

Reference: `~/per/portfolio`. Each of these adds real maintenance cost — do not adopt pre-emptively.

## Multi-locale

Needed when the site ships more than one language. Adds `next-intl`, a `[locale]` route group, and a
middleware matcher.

- `getLocalizedPath(locale, pathname)` encodes `localePrefix: "as-needed"` — the default locale gets
  no prefix.
- `getLanguageAlternates(pathname)` returns one entry per locale **plus `x-default`** pointing at
  the default locale. Feed it to `alternates.languages`.
- Guard every locale entry point with `hasLocale(routing.locales, locale)` → `notFound()` in
  layouts, `return {}` in `generateMetadata`, `404 Response` in route handlers.
- Call `setRequestLocale(locale)` at the top of every page body, otherwise the route drops out of
  static rendering.
- Translated slugs differ per locale → build alternates from the CMS translation group, not from the
  current slug.

## Sitemap index

Only when one `sitemap.ts` is no longer enough (large or CMS-driven URL sets). Replaces the
convention file with `sitemap.xml/route.ts` + `sitemaps/<child>.xml/route.ts`, plus helpers:

- `createSitemapXml(entries)` / `createSitemapIndexXml(paths)` / `createSitemapResponse(xml, seconds)`
- `escapeXml` for `& < > " '`
- `Cache-Control: public, s-maxage=N, stale-while-revalidate=N` on every XML response
- `xhtml:link rel="alternate" hreflang` per entry when multi-locale
- Keep typing entries as `MetadataRoute.Sitemap[number]` so the native shape is preserved

## RSS `feed.xml` and `llms.txt`

Thin route handler (`export const dynamic = "force-dynamic"`) delegating to a service that builds
the string. Reuse the same `escapeXml`. Cap the item count (~50). Only worth it with a real content
model behind it.

## CMS-backed content

- Service class + `import "server-only"` singleton export.
- Centralise queries in one module with `defineQuery` and `/* groq */` tags.
- `coalesce()` the SEO fields **in the query** (`coalesce(seo.title, title)`) so TypeScript never has
  to fall back.
- Run typegen so query results are typed, not `any`.
- Clamp pagination inputs in the service, not at the call site.

## Content structured data

- Type builders with `schema-dts`: `WithContext<BlogPosting>`, `WithContext<BreadcrumbList>`, …
- Emit conditionally: `[article, breadcrumbs, faq].filter((v) => v !== null)`.
- Make `robots.index` data-dependent where an empty listing would be thin content
  (`index: total > 0`).
- `openGraph.type: "article"` with `publishedTime` / `modifiedTime` / `authors` on detail pages.

## Traps observed in `portfolio` — avoid repeating them

| Trap | Do instead |
|------|-----------|
| Root OG image as `app/opengraph-image/route.tsx` — must be referenced by absolute URL and excluded from the middleware matcher | Use the `opengraph-image.tsx` file convention |
| Route literals (`"/blogs"`, `"/projects"`) duplicated across metadata, JSON-LD, sitemap, llms.txt while a `PATH` constant sits unused | One `ROUTES` source of truth, imported everywhere |
| `lastModified` hand-edited as a date string in a constants file | Derive it from the data (`_updatedAt`) or `new Date()` |
| Missing `error.tsx` / `global-error.tsx` | Ship both from the start |

---

## Quick checklist for a new project

- [ ] `SITE_CONFIG` (`name`, `description`, `baseUrl`, `locale`, `ogLocale`), `ROUTES`, `GENERAL_INFO` filled in
- [ ] `getSiteMetadata()` on the root layout, `getPageMetadata()` on every leaf route
- [ ] `OrganizationJsonLd` in `<head>`; per-page schema referencing it by `@id`
- [ ] `sitemap.ts`, `robots.ts`, `manifest.ts` (each with the eslint-disable line)
- [ ] `opengraph-image.tsx` + `twitter-image.tsx` render and don't crash the build
- [ ] `not-found.tsx` (noindex), `error.tsx`, `global-error.tsx`, `loading.tsx` where data is awaited
- [ ] `viewport` export with light/dark `themeColor`
- [ ] every `next/image` has `sizes`; exactly one `priority` above the fold
- [ ] `pnpm build` clean, then verify `/opengraph-image`, `/sitemap.xml`, `/robots.txt` in the browser
