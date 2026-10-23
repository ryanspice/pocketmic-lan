#!/usr/bin/env python3
"""Prepare local PocketMic LAN X drafts. Never connect, publish, or schedule.

Print JSON to stdout, or use --output for an exclusive-create local file.
Dates are proposals relative to a separately verified launch, not scheduled jobs.
"""

import argparse
from datetime import date, timedelta
import json
from pathlib import Path
import re
import sys
from urllib.parse import urlencode


SITE_URL = "https://canopydigital.ca/sites/pocketmic-lan/"
STATUS = "PREPARED - NOT SENT"
DRAFTS = (
    (0, "intro", "Introduce the development prerelease", (
        "I built PocketMic LAN to turn an Android phone into a Windows mic over a "
        "private LAN. MIT-licensed development prerelease. Routing into another "
        "app needs a separately installed virtual cable."
    )),
    (2, "setup", "Show the pairing and routing steps", (
        "PocketMic LAN setup: pair Android with the Windows receiver, test "
        "playback, then choose the virtual cable in your target app. I'm looking "
        "for feedback on the steps that feel confusing. Development prerelease."
    )),
    (4, "desktop", "Show current desktop behaviour", (
        "PocketMic LAN's Windows receiver stays in the tray when you close its "
        "window. Open it again to bring the same receiver back; use Exit to stop "
        "it. Small desktop details I've been working on. Development prerelease."
    )),
    (7, "routing", "Explain a practical setup boundary", (
        "A PocketMic LAN setup detail: receiving phone audio and making it a "
        "microphone in another Windows app are separate steps. The second needs "
        "a virtual cable installed separately. Development prerelease."
    )),
    (10, "local", "Explain the local audio hop", (
        "PocketMic LAN sends phone mic audio to the receiver over your private "
        "LAN without a PocketMic account or cloud relay. Your meeting or "
        "streaming app still has its own online behaviour. Development prerelease."
    )),
    (14, "feedback", "Ask for focused setup feedback", (
        "Trying the PocketMic LAN Android/Windows development prerelease? "
        "I'd like to hear which setup step needs work: pairing, selecting the "
        "PC, or virtual-cable routing. Please keep keys, QR codes and private "
        "addresses out of public feedback."
    )),
)


def campaign_name(value):
    if not re.fullmatch(r"[a-z0-9_-]{1,80}", value):
        raise argparse.ArgumentTypeError(
            "campaign must contain 1-80 lowercase letters, digits, _ or -"
        )
    return value


def launch_date(value):
    try:
        parsed = date.fromisoformat(value)
    except ValueError as exc:
        raise argparse.ArgumentTypeError("launch date must be YYYY-MM-DD") from exc
    if parsed.isoformat() != value:
        raise argparse.ArgumentTypeError("launch date must be YYYY-MM-DD")
    return parsed


def prepare(campaign, start):
    posts = []
    for day, content, purpose, copy in DRAFTS:
        # ASCII copy + one URL: X documents that a URL consumes 23 characters.
        # The final live composer remains authoritative for edited copy/media.
        if not copy.isascii():
            raise ValueError("draft copy must be ASCII for this count estimate")
        weighted_length = len(copy) + 1 + 23
        if weighted_length > 280:
            raise ValueError(f"draft {content} exceeds the 280 character estimate")
        parameters = {
            "utm_source": "x",
            "utm_medium": "organic_social",
            "utm_campaign": campaign,
            "utm_content": f"d{day:02d}_{content}",
        }
        url = SITE_URL + "?" + urlencode(parameters)
        posts.append({
            "id": parameters["utm_content"],
            "day_after_verified_launch": day,
            "proposed_date": (start + timedelta(days=day)).isoformat() if start else None,
            "proposed_time": "12:00" if start else None,
            "timezone": "America/Toronto",
            "channel": "x",
            "status": STATUS,
            "purpose": purpose,
            "text": copy + " " + url,
            "estimated_x_characters": weighted_length,
            "live_composer_check_required": True,
            "utm": parameters,
        })
    return {
        "schema_version": 1,
        "status": STATUS,
        "campaign": campaign,
        "site_url_from_repository": SITE_URL,
        "live_site_and_downloads_verified_by_this_script": False,
        "account_selected": False,
        "external_schedule_created": False,
        "launch_date_supplied_by_operator": start.isoformat() if start else None,
        "release_gate": (
            "Verify live site/downloads and current claims; select the owner account; "
            "review each draft and platform rules before scheduling externally."
        ),
        "posts": posts,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--campaign", type=campaign_name, default="pocketmic_dev_intro")
    parser.add_argument(
        "--launch-date", type=launch_date,
        help="YYYY-MM-DD for day zero after live verification; does not verify it",
    )
    parser.add_argument(
        "--output", type=Path,
        help="new local JSON file; refuses to overwrite or create parent folders",
    )
    args = parser.parse_args()
    try:
        payload = json.dumps(prepare(args.campaign, args.launch_date), indent=2) + "\n"
        if args.output:
            with args.output.open("x", encoding="utf-8", newline="\n") as stream:
                stream.write(payload)
            print(f"{STATUS}: {args.output.resolve()}", file=sys.stderr)
        else:
            sys.stdout.write(payload)
    except (OSError, ValueError, OverflowError) as exc:
        parser.exit(1, f"error: {exc}\n")


if __name__ == "__main__":
    main()
