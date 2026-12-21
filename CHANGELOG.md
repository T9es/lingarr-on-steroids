# Changelog

All notable changes to Lingarr on Steroids are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Dates are written in ISO 8601 (`YYYY-MM-DD`).

## [Unreleased]

## [3.1.0] - 2026-12-21

New installs work again, translations start from better subtitles, and most pages are redesigned.

### Upgrading

- **From v2.x:** the container runs as user `1654` since v3.0.0, not as root. If Lingarr stops with a
  read-only database or cannot write subtitles, give that user the config folder
  (`chown -R 1654:1654 /path/to/config`) or set `user:` in your compose file to the owner of your files.
- **SQLite:** new installs did not finish on v1.1.1 to v3.0.0. If the new version still reports a failed
  migration, there is no library in that database yet: delete `lingarr.db` and start again.
- **CrofAI** is gone; pick another provider first if you use it (see Removed).

### Changed

- **Translation progress** follows the provider's answer as it streams in during batch translation,
  instead of jumping only when a whole batch comes back. Each translated line that arrives moves the
  bar, on the Dashboard and the Translations page alike. The bar never moves backwards when a batch is
  retried or split, and it only reaches 100% once the batch has been checked and saved. Single-line
  translation already reported per line and is unchanged. A provider that does not stream (LocalAI's
  generate API) keeps the old per-batch steps, and a model that thinks before answering shows no
  movement until it starts writing.
- **Dashboard** panels use flat theme-aware cards, semantic status colours, and drill-down links to
  Movies, TV Shows, Translations, Tasks, and Logs while keeping the movable and resizable Configure
  grid and phone layout. The default layout puts Media Overview and Active Translations at the top
  with no empty grid gaps, Translation History reads live theme colours for chart labels and uses a
  compact summary line like API Usage, and Job Queue and Error Log use divided rows and readable
  timestamps.
- **Services** settings are organised into four sections (Provider & languages, Prompts, Requests &
  batching, and Custom parameters) matching Subtitle settings, with the "Try it on a subtitle"
  button in the page header, compact `SettingRow` inputs for retries and batching, and theme-aware
  token-usage and NanoGPT notices.
- **Translations** and **Blocked media** use the same layout as Movies and TV Shows: search, filter
  chips with counts, tidy rows with status badges, and a side panel for details, failure messages,
  and translation logs instead of dense tables, clipped scroll boxes, and modals. Search now filters
  in-progress, failed, queued, and blocked items, and the progress bar and log levels use theme
  colours instead of gradients and fixed colours.
- **Movies** show a poster for each title and a status in plain words. Pick **List** or **Posters**,
  search, and narrow the library to what is translated, still to translate, waiting for a source,
  needs attention, or excluded, each with its count. A movie's subtitles, rules (exclude, prioritize,
  delay) and actions (translate, recreate, integrity check) are in a side panel instead of eight
  columns, so the page also works on a phone. Copies of the same movie in more than one Radarr are
  still one line. The groups use the same states as **Blocked media**, so both pages agree.
- Status colours (translated, working, needs a look, failed) no longer depend on the theme, so they
  are readable in every theme including Solarized Light, and a theme with a red accent no longer
  makes a healthy library look broken. The status badge and subtitle pills use them everywhere.
- Posters come from the Radarr or Sonarr a title was synced from, in a small size, and are cached by
  the browser for a day. The picture proxy only serves files under `MediaCover`.
- **TV Shows** get the same page: posters, filter chips with counts, and a side panel with the
  seasons and episodes instead of nested tables. A show has no state of its own, so it takes the
  state of its most urgent episode (failed, OCR blocked, needs re-check, translating, to translate,
  waiting for a source, translated), and every show is under exactly one chip. Each row says how
  many episodes are translated. The show list no longer sends every picture's show again: a page of
  24 shows is 13 KB instead of 350 KB.
- The page counter reads "page 1 of 3 · 52 items", and the sort button and the subtitle menu use
  translated text instead of English.
- **API Usage** on the dashboard shows the last seven days as one summary line, a bar per day with
  failures in red, and a line per provider. It counts today, which the old chart left out, no longer
  calls a week a month, and shows 0% rather than 100% when nothing succeeded. The response of
  `/api/dashboard/api-usage` changed to match.
- A subtitle file with no language in its name is labelled **Unknown** instead of showing an empty
  pill.
- Removing your only Radarr or Sonarr server now stays removed on installs that once had the older
  single-server settings.
- **Trying the translator** is a panel on Services instead of the Translation Test page. Search your
  library or drop a subtitle file, and read the original beside the translation. The log, the
  requests sent and earlier tests are one click away. Old links still open it.
- **Help** is one page: answers to the common problems with a link to the right setting, a button to
  run setup again, a line on what each page is for, and the version details. It is translated into all seven languages. The full
  documentation now opens on GitHub instead of being copied into the app.
- **Setup** is eight steps that check as they go: connections are tested without saving, a new
  **Check your files** step finds folders Lingarr cannot open or write and maps the path for you, the
  translator gets a test line, and the last step summarises what still needs attention. It also covers
  automation and webhooks, and can be run again without losing what is configured.
- **Upload** is its own page in the sidebar: pick a language, drop files, press translate. It replaces
  the Upload Workspace tab under Translations and its settings tab, whose options are now behind
  **Upload settings** on the page. It is translated into all seven languages.
- **Folder sources** (formerly Custom Sources) are cards on Integrations, and their videos appear
  on the Movies and TV Shows pages under a **Folders** switch, with status badges and the same
  translate, exclude and priority actions.
- **Radarr and Sonarr cards** take their colours from your theme with a light orange or blue tint.
  A saved instance shows its connection, last sync and webhook URL, with **Sync now** and **Edit**.
- **Cards, modals and selects** share one set of theme surfaces and borders, so the pages that kept
  the older, darker look now match Services. That covers the folder picker, the translation compare
  view, Try it on a subtitle, the setup wizard, the usage cards and the integrity check.
- Form fields and toggles have neutral borders, so themes with a red accent no longer make every
  field look like an error. The Translations page, settings tabs and scrollbar follow suit.
- **Path mapping** is a section of the Integrations page instead of a settings page of its own. The
  mappings are rows with an empty state, a warning for rows left half-filled, and an explicit **Save
  changes** button. The old Mapping address redirects to it, so existing bookmarks keep working.
- **Subtitle settings** are four short sections (Source, Scanned, Output files, Checks) with one
  line of help per option and the rest behind **Details**. The quality gate moved there from Services.
- **Integrity** has one **Check my library** button. It reads every finished movie and episode and
  lists what is missing, outdated, incomplete, in the wrong language, badly formatted or built on a
  bad source. It changes and queues nothing; each row can be translated again, given another source
  or ignored.

- **Daily token limits** are now checked in one place in front of every token-metered provider
  (OpenAI, Anthropic, Gemini, DeepSeek, LocalAI, Chutes pay-as-you-go and NanoGPT). When a limit is
  reached, the request is paused with a clear reason and resumes at the reset time, or straight
  away when the limit or reset time is changed. Previously a request sat "In progress" while it
  waited, kept using the limit it had started with, and could wait for up to a day. The Services
  page shows a live meter, the reset time in your local time, a "paused until" notice, and saves
  explicitly instead of on blur. Gemini thinking tokens now count towards the limit, because
  Gemini bills them as output. Tools that call `/api/translate/content` or `/api/translate/line`
  get a 429 answer with the reason and a `Retry-After` time, and AI language detection leaves
  tracks untagged until its next scheduled run.

### Removed

- **CrofAI** as a translation provider, along with its config, usage card, API endpoints,
  `CROFAI_MODEL` / `CROFAI_API_KEY` environment variables and translation strings (the Crof.ai
  service is no longer available). If `service_type` is still `crofai`, pick another provider
  under Settings, Services. The `CROFAI_*` environment variables are now ignored, and old
  `crofai_*` setting rows stay in the database unused.
- The separate bulk integrity check, subtitle type validation, quality audit and **Apply Safe
  Settings** tools, with their API endpoints (`/api/media/bulk-integrity-check`,
  `/api/subtitle/validate-subtitle-type(s)`, `/api/subtitle/quality-audit`,
  `/api/diagnostics/safety-settings`). ASS repair is still there as **Repair files**.

### Fixed

- **Automatic source language picked the wrong track.** Tracks in different languages were decided by
  their order in the file, so a Danish or Romanian track listed first beat the English one. English
  now comes first, then the language that translates best. A subtitle file next to the video loses to
  a complete track inside it when the file is clearly the weaker language or holds only part of the
  dialogue. Finished translations are not redone because of this.
- **Files ending in `.en.srt` could be read as another language**, such as Japanese or Hebrew, from a
  word or tag elsewhere in the name. Only the part after the video's own name counts now, and a file
  without a language in its name is identified by its text.
- **A finished translation was sometimes made twice.** With "clean source" on, Lingarr removes drawing
  code from the source file while translating, and then took its own edit for a new source.
- **Media no longer stays on To translate without being translated**, and no longer fails for the same
  unusable track every night. The status, the queue and the translation now choose the source by the
  same rules, and Lingarr remembers which tracks turned out to be signs or songs only.
- **Dialogue tracks full of karaoke** are recognised as dialogue, and signs tracks with thousands of
  karaoke lines no longer pass as dialogue.
- **Tracks without a language** are identified from lines across the whole runtime instead of the
  first 30 seconds. Most are recognised without asking the translation provider, and the result is
  kept when the library syncs.
- **Asking the AI for a track's language** sends readable sentences instead of drawing code and karaoke
  syllables, which cost thousands of tokens and could leave an English track unidentified.
- **Drawing commands in SRT files.** Translations written as SRT from styled ASS subtitles could
  contain lines such as `m 0 0 l 100 0`. They are left out.
- **Text recognition that stopped partway** was accepted as complete, which left a translation that
  ends after a few minutes. Lingarr compares the result with the length of the track, tries once more,
  and then reports the failure. If no ordinary track can be read, it tries the forced one.
- **Retrying a failed translation** uses the source available now when the original one is gone or
  unusable. A track you picked yourself is never replaced.
- **Words that mix Latin and Cyrillic letters** in a translation are translated once more.
- **Gemini overloads in the middle of an answer** no longer make a translation fail. Lingarr keeps the
  lines that arrived, waits, and asks only for the rest. If a provider stays unavailable while Lingarr
  repairs missing lines, the request is paused and resumes later instead of being marked as failed.
- **Subtitle files that end early** no longer win over a complete track inside the video. A file whose
  last line comes well before the end of the episode is cut off or timed for another edit.
- **New installs could stop translating.** When the first translations finished at the same moment, the
  totals for the dashboard were stored more than once, and every later translation failed. Affected
  installs work again after updating.
- **Romanised lyrics** may stay as they are. An episode no longer fails because the words of a Japanese
  song came back unchanged.
- **Your own subtitles are never overwritten.** With file tagging off, a translation could replace a
  subtitle file you made yourself. It now gets its own name beside yours.
- **Leave the language out of file names** no longer translates the same item again on every run. With
  several target languages the language stays in the name, because the files would replace each other.
- **Embedding into the video:** signs and dialogue no longer replace each other, a signs track is never
  the default, the quality check runs before the video is changed, and a video Lingarr already
  embedded into is not translated again when "skip if already inside" is off.
- **Adding the subtitle into an uploaded video** keeps the existing tracks and their styling, works
  with image-based tracks, and says so when it fails.
- **Styling in SRT files:** italics, bold and underline are kept unless you choose to remove them.
- **ASS only** no longer leaves finished items on To translate.
- **Fix overlapping lines** and the **credit line** also apply to the SRT copy of an ASS translation,
  and two lines that start together are no longer cut to nothing.
- **Maintenance tasks** follow their switch and schedule at once instead of after a restart. Tasks that
  need automatic translation say so, and a task that is off no longer offers **Run**.
- **Skip if a captioned one exists** skips only the language that has it, not every target language.
- **Excluded media** is left alone by the nightly retry.
- **Translation delays** can be cleared again, and an empty field no longer shows 172800 hours.
- **API retries set to 0** means one attempt instead of none.
- **Old translations** with a tag in capital letters are cleaned up after an upgrade, as are WebVTT files.
- **Folder sources** translate an item again when its source changed or another format is needed.
- **NanoGPT weekly allowance** counts the last seven days instead of today.
- A failed attempt to add a subtitle into a video no longer leaves a full-size copy behind.
- **Token limits were ignored for batch translation.** The limit was only checked for one-line
  translations, so with batch translation on, a Gemini, OpenAI, Anthropic, DeepSeek or
  LocalAI limit never stopped anything. Every send path is now checked.
- **API translation progress** (`/api/translate/content`) counted one batch too many, so a request
  split in two showed 100% when only half of it was done.
- **LibreTranslate** languages are read from your configured server instead of libretranslate.com.
- **Search on SQLite installs** works again. Searching Movies or TV Shows, or the title search on the
  Services page, failed with an error because it used a PostgreSQL-only comparison. Typing `%` or `_`
  in a search now matches those characters instead of acting as a wildcard.
- A video without a text subtitle track no longer stops the rest of its upload batch from starting.
- Renaming an upload batch or changing its language no longer resets per-file choices about adding the
  subtitle into the video.
- Folder videos translated from a track inside the file are no longer marked stale afterwards,
  which could make automation translate them again. Ones translated before this update are
  re-translated at most once more.
- Folder videos get a translation status when scanned, **Translate** retries an earlier failure, and
  saving a large folder no longer waits for the scan.
- **New installs start again.** An empty PostgreSQL database failed on a duplicate
  `embedded_subtitles` table, and an empty SQLite database failed partway through its migrations.
  Existing databases are not changed. CI now boots the image against both before publishing.
- **A crashed SQLite start no longer blocks every later one.** It left a lock that the next start waited
  for without end.
- **Scheduled jobs are set up on first start.** Library sync, cleanup, statistics, retry and the
  other default jobs were never enabled. Jobs you switched off stay off; jobs that were never
  switched on or off are enabled on the next start.
- **The dashboard fills the screen on phones.** Its panels were about half as wide as the screen. The
  Media Overview panel no longer cuts off its second card, and running translations scroll inside
  their panel instead of being cut off.
- **Configure on the dashboard is only offered where panels sit side by side.** On a phone or a
  narrow window, dragging a panel saved a one-column layout over the one every screen shares.
- **The Movies and TV Shows pages unlock when you add a Radarr or Sonarr instance** in Settings,
  and posters load for instances configured that way.
- **Short episodes** with a finished translation show as Translated instead of To translate. A
  translation with fewer than 50 lines was treated as a stub, which a four minute episode never
  reaches. Now the limit follows the episode's runtime, and never goes above 50, so longer videos are
  judged as before. Lingarr no longer translates such an episode again over a complete one.
- **Short episodes** whose English track is already extracted can be translated again, for example
  into a new language. The track had fewer than 50 lines, so Lingarr treated it as a signs-only track
  and queued nothing, while the episode still read To translate. The same runtime-based limit now
  applies to the source, only ever lowering it, so longer videos are judged as before.
- Movies and episodes with no subtitles to translate from stay on **Waiting for a source** after
  Lingarr restarts, instead of going back to **Not checked yet** every time. The startup recovery for
  items stuck in that state now runs once. On the first start after this update it runs one last
  time, so those items show **Not checked yet** until the next sync, or until you run a sync from
  Tasks.

## [3.0.0] - 2026-07-06

Major release. 33 new features and 102+ fixes since v2.5.0. This is a substantial
change over v2.5.0 and users upgrading from a v2.x install should read the
[Migration notes](#migration-notes-for-3x-v300) before pulling the new image.

### Added

- **CrofAI as a supported AI translation provider.** New `CROFAI_MODEL` and
  `CROFAI_API_KEY` env vars. CrofAI is credits-only (Crof.ai no longer
  offers subscriptions as of v3.0.0); translations auto-pause when the
  credits balance reaches zero. Credits-only usage is exposed in the API
  usage widget.
- **OCR for bitmap subtitles.** DVD/VobSub, PGS, and other image-based subtitle
  tracks are now OCR'd into text and then translated like any other source.
  Two new translation states (`OcrPending`, `OcrBlocked`) cover the OCR
  lifecycle, and OCR detection is split into its own Hangfire job.
- **OCR-aware translation prompts.** Prompts now flag OCR'd source material so
  AI providers can be told about expected noise from OCR.
- **Auto source-language mode.** Source language can be auto-detected per cue
  using a `TranslationQualityScorer` that combines NLLB (FLORES-200 spBLEU)
  scores, LLM tier comparisons and language-family heuristics. Toggle in the
  onboarding language step and the source-language settings.
- **Per-provider circuit breaker.** A singleton `ProviderCircuitBreaker` tracks
  failures per translation provider and backs off automatically when error
  thresholds are crossed. A flaky Gemini or OpenAI endpoint will no longer
  drain your API quota.
- **Paused translation recovery.** Translation requests that hit provider rate
  limits (for example, Gemini 429) are paused with the worker slot held until
  the limit clears, instead of failing the request and losing the slot.
- **Post-translation quality gate.** After a batch finishes, surviving
  paragraphs are scored with a configurable tolerance. New settings toggle
  plus UI surface to review, edit, accept, or reject failing items. Default is
  on.
- **Failed-translation review and inline editing.** The quality-gate audit now
  exposes inline editing and an Accept / Reject flow, with batch Requeue All
  and Dismiss All buttons.
- **Configurable job scheduling.** Each Hangfire and translation job has its
  own enable toggle and per-job cron expression on the Schedule page.
- **MKV subtitle embedding fallback.** When translated subtitle output paths
  exceed filesystem limits (long anime file names are the usual culprit), the
  translation is embedded back into the original MKV instead.
- **Paused MKV and short output paths** are used when extracting translated
  embedded subtitles to avoid `File name too long` errors at extraction time.
- **NanoGPT provider.** Foundation, backend usage, settings UI, and
  subscription-aware reserves / weekly token allowance / auto-pause.
- **Frontend settings UI** for MKV embedding, untagged-stream language
  detection, and a request retry cap.
- **Batch LLM language detection.** Untagged subtitle streams are detected in
  bulk via the LLM.
- **TranslatedSubtitle safe-write.** Fixes that prevent `TranslatedSubtitle`
  from being overwritten with the source path when MKV embedding succeeds.
- **Configurable subtitle retry cap.** Failed translations can be retried up
  to a configurable cap before being permanently marked as failed. Failed
  translation requests are preferred over `AwaitingSource` when the queue is
  ordered.
- **Configured Subtitle translation pipeline hardening.** Many internal fixes
  to avoid corrupting source-sidecar mismatches and source-key drift.
- **ASS integrity tag-leakage checks.** Drawing artifacts and stale tags are
  stripped from ASS dialogues before translation.
- **Dashboard infinite scroll.** Translation history widget uses infinite
  scroll instead of paging.
- **Completed translation compare viewer.** Diff source vs translated text
  side by side after a translation completes.
- **Token streaming.** Translation providers now stream tokens silently to
  reduce first-token latency on long translations.
- **Upload workspace moved under translations workflow.** The Upload Workspace
  now lives as a tab inside the Translations page for fewer cross-page jumps.
  Custom Sources remains a top-level settings entry.
- **GitHub issue templates.** `.github/ISSUE_TEMPLATE/` now ships bug,
  feature, and setup templates.
- **Multiple unwindable dependabot bumps**, including `vue-tsc` 2.2.12 to
  3.2.6, `eslint` 9.x to 10.1.0, `follow-redirects`, `Microsoft.AspNetCore.SpaServices.Extensions`
  9.0.14 to 9.0.15, `DeepL.net` 1.20 to 1.21, `Microsoft.EntityFrameworkCore`
  9.0.11 to 9.0.14, and several Hangfire / EFCore / Npgsql patch bumps.
- **Auto-approve repeated sibling subtitle cues.** Repeated dialogue cues
  from the same subtitle track are now auto-approved during comparison,
  reducing manual review for multi-track sources.
- **Skip translation queueing for embedded target subtitles.** Subtitles
  that are already embedded in the target language are no longer queued
  for re-translation.
- **Git-aware release versioning.** `Directory.Build.props` now resolves
  the assembly version from `git describe` at build time, the Dockerfile
  forwards a `VERSION` build-arg, and `Lingarr.Core.csproj` no longer
  hard-codes the version. To cut a release, just tag `v3.0.0` and push.
  The Docker build workflow exports the tag-derived version as a GHA
  output and passes it through the new build-arg.
- **Dev-build badge shows the real version.** The aside's dev-build badge
  now reads `Dev <version>` (for example, `Dev 3.0.0-216-g39ae09b2`)
  instead of the previous generic `Dev Build` text. Falls back to the old
  text if the version cannot be resolved.
- **`TasksPage` (renamed from `SchedulePage`).** The page file, route,
  nav label, and i18n keys now use the `tasks` namespace. Internally the
  page was redesigned to use the shared `CardComponent`, a 1/2/3-column
  responsive grid, explicit loading and empty states, and a corrected
  SignalR teardown that captures and `.off()`s the same handler reference
  that was bound (the previous implementation `.off()`d with an empty
  no-op closure, which did nothing). 17 new `LingarrVersionTests` cover
  the dev/release detection logic.
- **New i18n keys** for OCR (`common.ocrRun`, `ocrRetry`, `ocrQueued`,
  `ocrProcessing`, `ocrReady`, `ocrBlocked`, `ocrUnsupported`, `ocrPreview`,
  `ocrApprove`, `ocrFailed`, `ocrApproveFailed`, `ocrPreviewFailed`,
  `ocrRequired`, `ocrQuality`, `ocrCueCount`), the dev-build badge
  (`common.devBuildWithVersion`), the navigation entries
  (`navigation.customSources`, `navigation.uploadWorkspace`), and the
  Tasks page (`schedule.noJobs`, `settings.automation.limitsDescription`)
  are now translated across all 7 supported locales.

### Changed

- **Media state machine extended from 9 to 11 states.** OCR lifecycles are
  now first-class. New states: `OcrPending`, `OcrBlocked`.
- **Onboarding wizard redesigned.** Re-running onboarding is the recommended
  way to pick up the v3 defaults for source mode, service selection, and
  subtitle defaults.
- **Settings page reorganised.** Subtitle settings, source-language handling,
  embedding, and quality-gate toggles were reordered. Some settings may have
  moved. Search the page rather than browsing by old position.
- **Schedule page renamed to Tasks.** The page now lives at `/settings/tasks`
  with the navigation label `Tasks`. The old automation block on the
  limits card is gone. If you had automation there, re-enable it on the
  new Tasks page.
- **Webhook validation order changed.** Sonarr webhooks now check event type
  before payload structure, matching the Radarr behaviour and removing false
  rejections.
- **Failed translation priority rule.** When picking the next translation
  request, `AwaitingSource` is preferred over `Failed` so retries take
  precedence over fresh failures.
- **Source-key matching is now strict.** Mismatched source keys fail fast
  instead of falling back to the wrong source.
- **Translation validation guards are more lenient by default.** A new
  batch-level relaxation reduces false positives. A UI toggle re-tightens the
  guard if you preferred the old strict behaviour.
- **Translate compare flow improvements.** Side-by-side compare shows the
  translated, not the source, when reviewing failed translations. Editability
  of "missing lines" is clarified, and Accept preserves translator metadata.
- **`CI` runs on `latest`, `main`, `develop`, `fix/**`, and `feat/**`.**
  Docker images are published from `main` and from `v*.*.*` tags. The
  Docker build now uses `fetch-depth: 0` and `fetch-tags: true` so non-tag
  pushes can still resolve a version from git.
- **Version reporting in the UI.** Dev builds now show the real git-describe
  version (`Dev 3.0.0-216-g39ae09b2`) instead of a generic `Dev Build`
  label. Update-available detection in the badge now triggers correctly
  between consecutive tag releases.
- **Subtitle settings grouped into a single card with row layout.**
  The subtitle settings UI was reorganised for clarity.
- **Tasks page layout redesigned.** The Tasks page (formerly Schedule)
  was visually redesigned with a cleaner layout.

### Fixed

- 102 fixes since v2.5.0, including but not limited to:
  - Stale subtitle source detection and re-translation of stale sources.
  - Bulk audit, accept endpoint, and compare-modal UI bugs.
  - `PathTooLongException` for anime with long filenames (MKV embed fallback).
  - Indexed unique constraints prevent duplicate translation requests.
  - Race conditions in embedded-subtitle extraction cleanup.
  - Frontend-side pagination freezes in translation compare table.
  - Hardening of the post-translation quality gate echo detection.
  - Repeated forced dialogue retranslation loops.
  - Subtitle sidecar integrity verifier reporting.
  - `PathTooLongException` resolved by MKV embed.
  - Untranslated source-sidecar mishandling when source-key mismatches.
  - `U+2019` (right single quote) breaking `mkvmerge` subtitle embedding.
  - OCR cache expiry causing wasteful re-translation cycles.
  - OCR queueing from OCR output after success.
  - OCR fallback when text-based source language not found.
  - VTT parser / writer position handling.
  - NanoGPT batch schema rejection for thinking models.
  - Backend usage field parsing for NanoGPT.
  - Async JSON-object batching for NanoGPT thinking models.
  - Circuit breaker Espresso thresholds once tripped.
  - Empty-string prompt instruction removed.
  - `usable_requests` decimal-vs-int mismatch on CrofAI usage API.
  - Provider retry suppression when circuit is open.
  - ASS compare and auto-complete output alignment fixes.
  - Dev-build badge SHA trimmed to fit in the sidebar.
  - Remaining English strings translated and mojibake in JSON fixed.
  - Diacritics restored in all localized READMEs.
  - Duplicate keys removed from en.json.

### Removed

- **CrofAI daily-quota tracking was removed.** Crof.ai no longer offers
  subscriptions. The previous daily-quota auto-pause hook is no longer
  relevant, and credits-exhausted auto-pause now handles the soft-cap
  behaviour.

### Migration notes for 3.x (v3.0.0)

These are the steps to take before and immediately after upgrading from any v2.x
release to v3.0.0. Skip none of them.

1. **Take a database backup.** There is no automatic settings migration from
   v2.x to v3.0.0. Postgres users should `pg_dump` and verify the backup
   before pulling the new image. SQLite users should copy the `lingarr.db`
   file out of `/app/config`.
2. **Re-run onboarding.** Default values, source-language handling, and
   service selection all changed. The new wizard picks the new defaults for
   you. Existing settings are kept across the upgrade unless you change them
   in onboarding.
3. **Re-enable any automation you had on the old Schedule page's limits
   card.** The automation block on the limits card is gone. The new
   Tasks page now owns all job scheduling, with per-job enable toggles
   and cron expressions. Re-enable any jobs you had configured.
4. **The Schedule page is now Tasks.** The page file was renamed from
   `SchedulePage.vue` to `TasksPage.vue`, the i18n nav label is now `Tasks`,
   and the page is the redesigned replacement for the old per-job automation
   card that used to live on the limits card. The route has been
   `/settings/tasks` since v2.x, so bookmarks should still work.
5. **Decide on the post-translation quality gate.** Default is on with a
   tolerance threshold that may reject some previously accepted translations.
   If you want the v2.x "accept all" behaviour, open Settings and toggle the
   quality gate off.
6. **Docker `:latest` is now v3.0.0.** Any `docker-compose.yml` pulling
   `ree0/lingarr-on-steroids:latest` will auto-upgrade on the next pull. If
   you want to stay on v2.5.0 for now, pin to the `2.5.0` tag explicitly
   before pulling.
7. **MySQL / MariaDB** are still not supported. This has not changed from
   v2.0.0. The supported engines remain PostgreSQL (default) and SQLite.
8. **Settings are not migrated automatically** between v2.x and v3.0.0. This
   has not changed from v2.0.0. A clean start is expected on upgrade.
9. **CrofAI subscriptions were dropped by Crof.ai.** The previous daily-quota
   auto-pause is no longer relevant. Credits-exhausted auto-pause handles
   the soft-cap behaviour. If you want a hard budget cap, configure the
   per-provider circuit breaker via the UI.

## [2.5.0] - 2026-03-27

Maintenance release. Polished the onboarding flow, hardened multi-instance
sync and webhooks, and landed a stack of media-state, dashboard, and
subtitle-reliability fixes including `AwaitingSource` auto-recovery, accurate
dashboard translation counts, dashboard widget-shrink-on-resize fixes, and
proper LLM token usage tracking. Re-introduced the webhook queue, WebVTT
support, network retries, and database indexes.

## [2.3.0] - 2026-02-12

Translation queue performance fixes plus embedded-subtitle extraction,
manual subtitle selection, and the integrity-check system.

[Unreleased]: https://github.com/T9es/lingarr-on-steroids/compare/v3.1.0...HEAD
[3.1.0]: https://github.com/T9es/lingarr-on-steroids/compare/v3.0.0...v3.1.0
[3.0.0]: https://github.com/T9es/lingarr-on-steroids/compare/v2.5.0...v3.0.0
[2.5.0]: https://github.com/T9es/lingarr-on-steroids/compare/v2.3.0...v2.5.0
[2.3.0]: https://github.com/T9es/lingarr-on-steroids/releases/tag/v2.3.0
