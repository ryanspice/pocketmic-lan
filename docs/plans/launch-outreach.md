# PocketMic LAN launch and outreach plan

Status: **PREPARED - NOT SENT**, 2026-10-23. This is a small organic introduction campaign. No account, Analytics property, telemetry integration, external draft, post, advertisement or posting schedule is created by this plan or its local helper. Any separate account work must have its own receipt.

## Start from the product people can actually try

Use **PocketMic LAN** as the public product name. The [README](../../README.md), [intent](../../INTENT.md), [0.1.7 release record](../releases/0.1.7/release.md) and [roadmap](roadmap.md) own the current product and acceptance claims.

- Android/Windows is an established **development prerelease** path. The APK is debug-signed and Windows packages are unsigned. Explain those download/install boundaries on the destination page.
- A phone sends audio over a trusted private LAN without a PocketMic account or cloud relay. A destination meeting/streaming app has its own online behaviour.
- Windows microphone routing needs a **separately installed virtual cable**. PocketMic does not ship its own Windows virtual microphone driver.
- Apple applications are development previews. Do not advertise App Store, TestFlight, notarization, physical-device acceptance or universal platform support.
- Do not promise measured latency, sustained reliability, security certification or compatibility with every named destination app without evidence for the exact candidate.
- Startup, Android Quick Actions, live tiles/widgets and Cortana integration require their own implementation and acceptance. Do not advertise them as released based on this request.

The repository names `https://canopydigital.ca/sites/pocketmic-lan/` as the public site. This is a source reference, not a live deployment receipt. `dev/v3/` is the canonical website candidate. At preparation time its subpages still contain `v0.1.5` while the README identifies `v0.1.7`; its [privacy page](../../dev/v3/privacy/index.html) also says that no Google Analytics is installed. Reconcile the actual deployment payload and privacy copy before promoting or instrumenting it. This plan does not edit or deploy the site.

**Day zero** is the date the owner verifies the live page, correct release/download links, candid installation instructions and a usable setup guide for the intended audience. The six proposed posts below are relative to that date, not to the date this document was written. Reuse acceptance for the exact unchanged release; a campaign does not require reinstalling, retagging or republishing it.

## Google Analytics setup packet

GA4 uses a property with **Web, Android app or iOS app** data streams. A web stream needs a Google tag to collect website visits. Mobile streams use a linked Firebase project and the Analytics SDK; creating the property alone does not produce app or web data. An account Editor or higher must create the property. [Google setup guide](https://support.google.com/analytics/answer/9304153?hl=en).

Proposed account configuration for a separately recorded setup session:

| Field | Proposed value / action |
| --- | --- |
| Account | Reuse the owner's intended Analytics account after checking for an existing PocketMic property. Do not create a duplicate by assuming the selector is empty. |
| Property | `PocketMic LAN`; reporting timezone `America/Toronto`; currency `CAD` if an operational currency is required. These are proposed owner settings, not read-back values. |
| Website stream | `PocketMic LAN - Website`; canonical site `https://canopydigital.ca/sites/pocketmic-lan/`. The host contains other projects; route collection only to the PocketMic path and subpages. |
| Android stream | `PocketMic LAN - Android`; current package `com.canopydigital.pocketmic`. Check for an existing matching Firebase app before registering anything. SDK integration stays a separate Android task. |
| iOS stream | Deferred until that preview has its own telemetry decision and verified bundle identifier. |
| Windows receiver | No native Windows stream is offered by the GA4 setup flow. Keep receiver telemetry out of this desktop startup change. |
| Collection defaults | Proposed: no advertising integrations, Google Signals or ad personalization; review enhanced measurement before enabling it. Website tracking requires a revised privacy/consent implementation. |
| Receipt | Owner account identity, property/stream IDs, selected settings, creation time, and read-back links. Record collection as `NOT INTEGRATED` until code, privacy and live event checks pass. Never record credentials. |

Do not add a webview, synthetic website visit or embedded API secret to make the Windows receiver appear as a web app. Firebase's desktop C++ support is a development workflow with non-functional stubs for products outside its supported desktop subset; it is not evidence of production Windows Analytics support. GA4 Measurement Protocol is intended to supplement existing tagging/Firebase collection and requires a separate architecture decision. [Firebase desktop support](https://firebase.google.com/docs/cpp/setup?hl=en), [Measurement Protocol](https://developers.google.com/analytics/devguides/collection/protocol/ga4).

Adding collection would change the current no-telemetry product/site boundary. Account configuration, code integration, updated disclosures, consent behaviour and actual event receipt are separate deliverables. For a later Android implementation, default collection off and enable it only after the selected consent flow; Firebase documents both runtime collection control and disabling Advertising ID collection. [Android collection controls](https://firebase.google.com/docs/analytics/android/configure-data-collection).

The [existing site script](../../dev/v3/assets/subsite.js) emits local `pocketmic:conversion` DOM events and carries four validated UTM parameters through internal links. It does not send those events to an analytics service. A future adapter should map an allowlist, rather than forwarding arbitrary event detail:

| Proposed event | Allowed parameters | What it establishes |
| --- | --- | --- |
| `page_view` | Normalized PocketMic page path, allowlisted campaign values | A website page view after collection is enabled |
| `cta_click` | Enumerated `target`, enumerated `use`, campaign values | A clicked website link |
| `download_click` | `platform=android/windows`, public `release_version`, campaign values | A download intent; not a completed download or install |
| `setup_step_check` | Enumerated `step`, boolean `checked`, enumerated `use` | A self-reported checklist action; not verified audio |
| `feedback_open` | `destination=github`, campaign values | Opening the feedback destination; not a submitted issue |

Never send microphone audio, recordings, pairing keys/QR contents, `pmic://` URLs, host/IP/MAC addresses, PC or user names, Wi-Fi SSIDs, device serials, freeform diagnostics, report text or unfiltered URLs/query strings. Keep campaign labels about the creative, never the person. Normalize `page_location` and disable automatic URL/form/search capture that could forward these values before enabling collection. Google warns that page URLs and campaign parameters can accidentally contain personal information. [Google PII guidance](https://support.google.com/analytics/answer/6366371/).

For a future collection rollout, verify the consent-denied path sends nothing, internal/developer traffic is separated, each allowlisted event appears in DebugView/Realtime, forbidden parameters are absent, and published privacy text matches the delivered code. A successful setup checklist remains separate from physical audio acceptance.

## Campaign links and useful outcomes

Use lowercase labels with letters, digits, underscores and hyphens, at most 80 characters each, matching the current site's UTM allowlist:

| Parameter | Convention |
| --- | --- |
| `utm_source` | `x`, `reddit`, `github` or the specific publication |
| `utm_medium` | `organic_social` for X/Reddit; `referral` for a publication |
| `utm_campaign` | One campaign identity, initially `pocketmic_dev_intro`; use a new identity for a materially different release campaign |
| `utm_content` | Stable creative identity such as `d00_intro`, `d02_setup`, `d14_feedback`; include a community suffix only where applicable |

Example: `https://canopydigital.ca/sites/pocketmic-lan/?utm_source=x&utm_medium=organic_social&utm_campaign=pocketmic_dev_intro&utm_content=d00_intro`. These values describe referral traffic when collection exists; adding UTM parameters does not install Analytics. [GA4 campaign URL guidance](https://support.google.com/analytics/answer/10917952?hl=en).

Evaluate qualified setup feedback, confirmed reproduction steps and clearer instructions before follower counts. Report website clicks, self-reported checklist activity, installs, audible routing and measured performance as distinct signals. If Analytics remains unintegrated, mark those traffic metrics unavailable and use public feedback counts without inventing attribution.

## X account and six-post calendar

Prepare a project account under the owner's control. Suggested handle candidates are `PocketMicLAN` and `PocketMicApp`; availability is unchecked. Suggested display name: **PocketMic LAN**. Draft bio:

> Phone mic, private LAN, desktop receiver. Android/Windows development prerelease. Open source. Separate virtual cable needed for Windows mic routing.

Use the existing product mark and a redacted application screenshot. Keep pairing keys, QR codes and private addresses out of profile media. Link the verified public site. Recovery/login information belongs in the owner's normal secure account management, not this repository.

Prefer the signed-in account's available native scheduling UI for a small reviewed batch. X documents scheduling through X Pro and its Ads composer, but availability and account eligibility must be checked live; do not assume any particular scheduler is free. Its API currently uses purchased pay-per-use credits, so a free language-model agent is not proof of free posting access. This task does not buy credits or create an advertising campaign. [X Pro scheduling](https://help.x.com/en/using-x/advanced-xpro-features), [X scheduling guide](https://help.x.com/en/business-and-advertising/scheduled-tweets), [X API pricing](https://docs.x.com/x-api/getting-started/pricing).

X permits informational automated broadcasts subject to its rules; it prohibits spam, duplicative posts and unsolicited automated mentions/replies. Use one project account, distinct useful posts, and human replies to actual questions. No auto-follow, auto-like, keyword-reply bot, copied cross-account campaign or unsolicited DM campaign. Recheck the rules before enabling any later posting integration. [X automation rules](https://help.x.com/en/rules-and-policies/x-automation).

Proposed time: **12:00 America/Toronto**, chosen for a manageable owner review window, not as a claim about optimal reach. Review or pause later posts when a download/setup problem emerges.

| Day after verified launch | Topic | Visual / purpose |
| --- | --- | --- |
| 0 | Introduce the Android/Windows development prerelease and virtual-cable requirement | Current redacted receiver + phone screenshot; link setup/downloads |
| 2 | Explain pairing, initial playback, then destination-app routing | Three-step diagram or verified clip; ask which step is confusing |
| 4 | Show close-to-tray, reopen and explicit Exit | Short desktop clip from the exact build; no unaccepted startup claims |
| 7 | Explain receiving audio versus selecting a Windows microphone | Clearly label the separately installed cable |
| 10 | Explain the private-LAN hop and destination-app boundary | Simple transport diagram; no absolute privacy or performance claims |
| 14 | Ask for focused setup feedback | Redacted issue template; no claim of new fixes without a new receipt |

The actual six short draft texts and campaign links are generated by [prepare-launch-posts.py](../../scripts/prepare-launch-posts.py). It only prints JSON or exclusively creates a requested local JSON file. It has no network code, model invocation, credentials, OS task, account session or external scheduler. Outputs remain **PREPARED - NOT SENT** and explicitly report that live verification has not been performed.

```powershell
python scripts/prepare-launch-posts.py
# After verifying day zero, replace YYYY-MM-DD with that actual date:
python scripts/prepare-launch-posts.py --launch-date YYYY-MM-DD --output release/pocketmic-launch-drafts.json
```

The output path's parent must already exist and existing files are never overwritten. The script estimates the current 280-character X limit using ASCII copy plus 23 characters for one shortened URL; review the final composer after edits or media. [X link counting](https://help.x.com/en/using-twitter/how-to-tweet-a-link.html).

For a later real scheduler, preserve draft IDs and distinct proposed dates, require a selected owner account and individually reviewed text, then record external schedule IDs, timezone and read-back results. Support cancellation and avoid duplicates by checking recorded/live schedules before retrying an ambiguous result. Creating the local JSON is not an external schedule.

## Forums and Reddit: narrow candidate list

These are research candidates, not approved posting destinations. Fit assessments are our inference from product/audience overlap. Re-read the community's live rules, pinned threads and AI-content policy on the day of posting; record the rule URL, check time, correct thread/flair and account eligibility before selecting a destination. A public project or MIT licence does not waive self-promotion rules. Nothing has been sent to moderators.

| Destination | Fit hypothesis | Current evidence and next gate |
| --- | --- | --- |
| `r/droidappshowcase` | Android users looking to try an app | `r/androidapps`'s May 2026 moderator announcement redirects all self-promotion, app ideas and app feedback here. The showcase rules page did not expose its rule text in this research, so permission, flair and frequency remain unchecked. [Moderator announcement](https://www.reddit.com/r/androidapps/comments/1tphf6p/randroidapps_mod_update_quality_over_quantity/), [showcase rules](https://www.reddit.com/r/droidappshowcase/about/rules/) |
| `r/androidapps` | Relevant audience, closed to this campaign | Do **not** use old `[DEV]` or weekly self-promotion-thread advice: the newer moderator announcement says self-promotion belongs in the sister community and removes the old megathread. [Current announcement](https://www.reddit.com/r/androidapps/comments/1tphf6p/randroidapps_mod_update_quality_over_quantity/) |
| `r/github` recurring promotion thread | Open-source project discussion | A moderator-created self-promotion thread asks for a project description, repository link and useful context. Find and verify the currently active pinned thread; the linked 2025 thread is evidence of the format, not a current posting target. [Moderator thread](https://www.reddit.com/r/github/comments/1jy8rea/promote_your_projects_here_selfpromotion/) |
| `r/opensource` / `r/SideProject` | Implementation discussion / general project feedback | Public rules pages returned no substantive rule text. Keep both unapproved; check current self-promotion, account and AI-content rules in the owner's signed-in UI before preparing a community-specific submission. [Open-source rules](https://www.reddit.com/r/opensource/about/rules/), [SideProject rules](https://www.reddit.com/r/SideProject/about/rules/) |
| Hacker News / Show HN | Technical discussion of LAN audio and desktop lifecycle | Show HN requires something people can try, personal involvement and availability to discuss it. HN's current guidelines prohibit generated or AI-edited posts and automated posting; this plan intentionally supplies no HN submission copy. The owner must write it personally and check the current temporary restrictions/account eligibility. [Show HN](https://news.ycombinator.com/showhn.html), [HN guidelines](https://news.ycombinator.com/newsguidelines.html), [current restriction notice](https://news.ycombinator.com/showlim) |
| OBS community resources | A possible later resource for creators using a virtual cable | Defer: the resource policy asks for release-ready submissions, clear third-party identity and AI-use disclosure, and permits rejecting largely AI-written resources. PocketMic is a development prerelease with open routing acceptance. No implication of OBS affiliation, no OBS logos, and no support-thread advertising. [Resource policy](https://obsproject.com/forum/threads/forum-resource-and-ip-policy.178569/), [forum terms](https://obsproject.com/forum/help/terms/) |

Draft for a Reddit destination **only after its rules allow this format and AI-assisted text**:

> I'm building PocketMic LAN, an MIT-licensed project that sends an Android phone's microphone to a Windows receiver over a trusted private LAN. I'm the developer. It's a development prerelease: the APK is debug-signed and the Windows package is unsigned. To use it as the microphone in another Windows app, you need a virtual cable installed separately.
>
> I'd like feedback on setup: is pairing clear, is the selected PC obvious, and does the guide explain the virtual-cable step? I haven't established a general latency claim or support for every phone/router/destination app. Apple builds are development previews.
>
> Source and current development downloads: https://github.com/ryanspice/pocketmic-lan
>
> Please leave pairing keys, QR codes, private addresses and raw diagnostics out of public replies.

Adapt this to the selected community's actual rules and the owner's voice. Do not mass cross-post, invent customer testimonials, request coordinated votes, advertise inside unrelated support questions or have an agent impersonate an independent user. Reserve time to answer real setup questions and turn reproducible issues into the existing project tracker.

## Execution order and open work

1. Finish and verify the desktop startup change separately. Its code/build evidence does not establish physical audio or authorize a website deployment.
2. Record the intended GA owner account and create/read back the approved property/streams if access permits. Keep collection `NOT INTEGRATED` until its own implementation and privacy work is accepted.
3. Reconcile site/release metadata, downloads, privacy copy and the exact live page. Record day zero.
4. Select/create the owner-controlled X account, verify identity/handle and native scheduling access. Review the six local drafts with current screenshots and record any real scheduled-post IDs separately.
5. Select **one** permitted community and its current rules. Publish only through a separately authorized execution step, in the required human or assisted form. Review feedback before adding another destination.

Confidence: product claims are grounded in current repository documents and policy research dated 2026-10-23. Live site delivery, signed-in Analytics/X state, handle availability, subreddit rule text and posting eligibility remain unverified here.
