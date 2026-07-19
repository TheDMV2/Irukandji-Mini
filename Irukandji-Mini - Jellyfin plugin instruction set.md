# Irukandji Mini Image Optimizer — Build Specification

This document is the complete spec for a Jellyfin plugin, "Irukandji Mini Image Optimizer,"
that (1) overrides the hardcoded output-quality value on WebUI image requests for any
lossy image format (JPEG, WebP). It will change the format of non-transparent PNG files to JPG and the format of transparent PNG files to Webp.

When a shorter name is desired, call the project "Irukandji Mini", and if whitespaces are not allowed, use "Irukandji-Mini".

Sections are ordered by **build dependency**, not by feature number — build the cache
primitive before anything that calls it, build the config schema before any feature that
reads from it.

---

## 0. Identity & constraints

- **Target runtime:** .NET 9, `net9.0` class library.
- **Jellyfin server:** the plugin must run correctly on `10.11.11`, but should not be
  artificially restricted to that exact patch build — it should work on any `10.11.x`
  release. These are two separate mechanisms; don't conflate them:
  - **Build-time (compile against a concrete version):** pin `Jellyfin.Model` and
    `Jellyfin.Controller` NuGet packages to `10.11.11` with
    `<ExcludeAssets>runtime</ExcludeAssets>`. NuGet needs a real, published version
    number to compile against — this pin is a build necessity, not a compatibility
    statement, so leave it as-is.
  - **Runtime (declare which server versions can load the plugin):** in the plugin
    manifest (`targetAbi`, set in `build.yaml`/`meta.json` per the plugin template), set
    the minimum compatible version to `10.11.0.0` rather than the exact patch build.
    Jellyfin's plugin catalog compares the server's version against `targetAbi` — pinning
    this to the exact patch (`10.11.11.0`) is what causes the server to report the plugin
    as "NotSupported" on any other 10.11.x patch, even though nothing about the plugin
    actually requires that specific patch. Verify this against the current
    `jellyfin-plugin-template` docs before building, since ABI-compatibility behavior can
    change between template versions.
- **Image library:** SkiaSharp 3.119.4, but prefer consuming Jellyfin's own `IImageEncoder`
  (implemented by core's `SkiaEncoder`) via dependency injection over adding a second raw
  SkiaSharp package reference. This avoids loading a second native Skia binary into the
  process and guarantees resize/crop output matches what core already produces. Only add a
  direct SkiaSharp reference if `IImageEncoder`'s surface can't do something you need.
- **Naming:** the project name is decided — **Irukandji Image Optimizer** (short form:
  Irukandji), named after the small jellyfish species, drawing a deliberate link between
  "Jellyfin" and "small" without using either restricted pattern. It contains neither
  "Jellyfin" nor a "Jelly[word]"/"[word]fin" pattern, so it satisfies the naming
  constraint below — no need to re-derive a name. Use this name (and "Irukandji" as the
  short form) when generating the GUID, NuGet package ID, namespace, and repo layout
  (Section 6). You may reference Jellyfin only in a subtitle/description, e.g.
  "Irukandji Image Optimizer — a Jellyfin plugin for image quality and caching."
  General constraint for reference: do not use "Jellyfin" in the plugin name, and avoid
  "Jelly[word]" / "[word]fin" patterns.
- **Tone:** in code comments, the README, and any config-page copy, avoid
  self-congratulatory or absolute language — words like "perfectly," "flawlessly,"
  "seamless," or "blazing fast" read as overclaiming and are the kind of phrasing
  Jellyfin maintainers specifically push back on in AI-assisted contributions. State
  what the code does, plainly, not how well it does it.
- **AI-assisted disclosure:** since this project is built substantially with LLM
  assistance and will be published, include a short, plain disclosure note in the
  README (Jellyfin's community policy for third-party LLM-built tools asks for this;
  it does not require you to avoid AI assistance, just to say so).
- **Structure reference:** follow `jellyfin/jellyfin-plugin-template` conventions
  (see repo layout in Section 6).
- **Documentation version — verify against 10.11.x, not 10.9.x:** for every
  Jellyfin-specific API surface this plugin touches (`IAuthorizationContext`,
  `ILibraryManager`, `IUserViewManager`, `IImageEncoder`/`SkiaEncoder`, the plugin
  manifest/`targetAbi` mechanism, dashboard web components like `emby-input`, etc.),
  confirm current behavior against documentation and source for the `10.11.x` release
  line specifically — the official docs (`https://jellyfin.org/docs/`) and, where prose
  docs don't cover something, the `10.11.x`-tagged source of `jellyfin/jellyfin` on
  GitHub. Do not rely on `10.9.x`-era docs, blog posts, forum answers, or older plugin
  examples as a reference for how something currently works: server internals, plugin
  ABI conventions, and dashboard components have all changed across the 10.9 → 10.11
  releases, and carrying over outdated assumptions can produce a plugin that fails to
  compile, fails to load (`targetAbi` mismatch), or misbehaves at runtime in ways that
  are hard to trace back to a stale reference. If a search result or cached knowledge
  doesn't state which server version it describes, treat it as unverified and check it
  against 10.11.x before building on it.

---

## 1. Config schema (define first — every feature below references these fields by name)

| Field | Type | Default | Notes |
|---|---|---|---|
| `TargetQuality` | int | `76` | the field backs the quality-rewrite for **every lossy format this plugin intercepts**, not JPEG alone (currently JPEG and WebP; see Section 3). Default is 76. UI should show a hint that 20–66 is the *recommended* range, even though the default itself sits outside that range — this is intentional per the original spec, not an inconsistency to silently fix. Allow the raw input range to be wider (e.g. 1–100) so an admin isn't blocked from setting an unusual value; the 20–66 note is guidance, not a hard clamp, unless you're told otherwise. Note the 20–66 hint was originally chosen with JPEG's quality curve in mind — JPEG and WebP don't necessarily hit the same perceptual quality at the same numeric value, so treat that hint text (not the underlying 1–100 range) as adjustable if testing shows WebP wants a different sweet spot. |
| `MobileQuality` | int | `55` | this value will be used for clients while are detected as mobile clients (on a phone or similar). Recommend to the user that the value should be the same or lower as 'TargetQuality'.

---

## 2. Quality-rewrite middleware (Function 1 — build second, it's low-risk and independent)

- Register via `IPluginServiceRegistrator` → `IStartupFilter` → ASP.NET Core middleware.
- Match requests against the image route pattern (`/Items/{id}/Images/{type}` and
  friends). For matches, rewrite the `quality` query value to `TargetQuality` from
  config **before** the core `ImageController` parses the query string.
- This is safe to run early in the pipeline (even before authentication) — it isn't
  skipping any of Jellyfin's own processing or security checks, only changing an input
  value that core still fully validates and acts on.
- **Apply the rewrite to any lossy output format being intercepted, not JPEG alone.**
  Currently that means JPEG and WebP — both have a real, meaningful `quality` value in
  Jellyfin's/SkiaSharp's encoders. Skip rewriting when the requested format is lossless
  (PNG), where a `quality` value has no meaningful effect on output and shouldn't be
  rewritten just because a query string happens to carry one. This brings the rewrite's
  format scope in line with the cache's format scope (Section 2 caches JPEG, PNG, and
  WebP), with PNG remaining the one exception: cached, but never quality-rewritten.
- **WebP-specific detail to verify before building:** confirm how Jellyfin's
  `SkiaEncoder` invokes SkiaSharp's WebP encoder — SkiaSharp's WebP path supports both a
  lossy mode (where `quality` matters) and a lossless mode (where it doesn't), selected
  via `SKWebpEncoderOptions`/`SKWebpEncoderCompression`. If a WebP request's encoding
  mode is lossless by default in core, rewriting `quality` for it would be a no-op — in
  that case, treat WebP as functionally lossless for *this middleware's* purposes (skip
  the rewrite) even though it's still cached (Section 2). Verify this against 10.11.x
  source per the documentation-version guidance in Section 0, not assumptions carried
  over from an older Jellyfin release.
- Identify mobile users to serve them the lower quality image with 'MobileQuality'
- Detect when non-transparent PNG files are requested, and convert them to JPG images to serve to the client instead. Use the fastest method possible without scanning every pixel in the image to decide if the image.
- Detect when transparent PNG files are requested, and convert them to WebP images to serve to the client instead. Use the fastest method possible without scanning every pixel in the image to decide if the image.

---

## 3. Config page (build last, depends on everything above)

- The config page renders inside Jellyfin's existing dashboard chrome and already
  inherits its dark theme/fonts/spacing. Reuse existing Jellyfin form-control web
  components (`emby-input`, `emby-checkbox`, `emby-select`) with a tighter custom CSS
  override for padding/margins on a wrapping container, rather than building controls
  from scratch — this is both less code and more "less whitespace than normal Jellyfin"
  than a hand-built layout would be.
- Fields, sized to content (a 20–66 quality field doesn't need a full-width box),
  checkboxes with labels inline, one-line `<small>` helper text rather than separate
  description paragraphs.

### 4. Visual design guidance (build an attractive, modern config page — not a bare form)

- **Don't hardcode a guessed Jellyfin brand palette.** Jellyfin's own branding
  documentation currently states the project is mid-rebrand and that its published
  guidelines (including the logo) are outdated — so treat any specific brand hex code
  recalled from training data or search results as unverified, not as ground truth to
  copy into CSS. The reliable approach is to derive the plugin's accent color from
  whatever the running 10.11.x dashboard already exposes at build time rather than
  picking a color independently: check whether the bundled stylesheet defines a CSS
  custom property for it (confirm the actual variable name against 10.11.x source, don't
  assume one) and reference that variable directly; failing that, apply the same classes
  Jellyfin's own primary buttons/toggles already use (e.g. `raised button-submit`,
  `emby-checkbox`) so those elements inherit the current theme's accent without the
  plugin ever encoding a specific hex value itself. This is the only approach that
  survives a rebrand without needing a follow-up patch, and it's the same
  verify-against-10.11.x-don't-assume discipline already required in Section 0.
- **Reuse Jellyfin's existing icon set (Material Icons)** for section headers or the
  stats display, rather than introducing a new icon library or emoji — the dashboard
  already loads Material Icons globally, so this costs nothing extra and keeps the page
  visually consistent with the rest of the dashboard.
- **Show a loading/skeleton state, not zeros, on first paint.** Since stats arrive via
  an async poll, the fields should visibly look like they're loading rather than
  briefly showing `0` values that read as a broken or empty cache.
- **Keep focus outlines and text contrast intact.** Whatever CSS override handles
  spacing (see the "tighter than normal Jellyfin" note above) must not strip native
  focus states or reduce contrast below what the base dashboard already meets — a denser
  layout and an accessible one aren't in tension, but they can be broken by the same
  careless override if this isn't called out explicitly.

---

## 5. Explicit non-goals (state these to the agent to prevent scope creep)

- No modification of Jellyfin core source.

---

## 6. Suggested repository layout

```
Irukandji-Mini/
├── README.md                  (includes LLM-assisted disclosure note)
├── build.yaml                 (plugin manifest source, per template)
├── Irukandji.csproj
├── Plugin.cs                  (BasePlugin<PluginConfiguration>, IHasWebPages)
├── PluginServiceRegistrator.cs (IPluginServiceRegistrator)
├── Configuration/
│   ├── PluginConfiguration.cs (BasePluginConfiguration)
│   └── configPage.html        (embedded resource, with JS inside)
├── Middleware/
│   └── QualityRewriteMiddleware.cs
└── Services/
    ├── ClientDetector.cs        (Authorization-header Client= parsing + mobile-web check)
    └── ImageEncoding.cs         (thin wrapper around core IImageEncoder)
```

---

## 7. Acceptance checklist (manual verification before calling this done)

- [ ] Requesting a JPEG image via the WebUI returns bytes actually compressed at the
      configured `TargetQuality`, not the client's hardcoded value.
- [ ] Requesting a WebP image via the WebUI shows the same override — bytes compressed
      at `TargetQuality` (or confirmed as a deliberate no-op if core encodes WebP
      losslessly by default; see the verification note in Section 3).
- [ ] Requesting a non-transparent PNG image is converted to a compressed JPG.
- [ ] Requesting a transparent PNG image is comverted to a transparent WebP.
- [ ] Config page loads inside the dashboard, saves correctly, and reflects saved values
      on reload.
- [ ] Config page fields are grouped into clearly labeled sections, the accent color comes from Jellyfin's
      existing theme mechanism rather than a hardcoded hex value the plugin introduced.
- [ ] No code comment, README line, or config-page label uses overclaiming language
      ("perfectly," "flawlessly," "seamless," etc.) — per the tone guidance in Section 0.
- [ ] Every Jellyfin-specific API used was checked against `10.11.x` docs/source, not
      `10.9.x`-era references — per the documentation-version guidance in Section 0.
