#!/usr/bin/env python3
"""Build the AltStore / SideStore source JSON for a release.

Usage: altstore-source.py VERSION TAG IPA_PATH OUTPUT_PATH
"""

from __future__ import annotations

import datetime
import json
import os
import sys


def main() -> int:
    if len(sys.argv) != 5:
        print(__doc__, file=sys.stderr)
        return 2
    version, tag, ipa_path, output_path = sys.argv[1:5]
    if not os.path.isfile(ipa_path):
        print(f"IPA not found: {ipa_path}", file=sys.stderr)
        return 1
    repo = os.environ.get("GITHUB_REPOSITORY", "davidfilimon/jesty-public")
    ipa_name = os.path.basename(ipa_path)
    download_url = f"https://github.com/{repo}/releases/download/{tag}/{ipa_name}"
    source = {
        "name": "Jesty",
        "identifier": "com.jesty.altstore-source",
        "apps": [
            {
                "name": "Jesty",
                "bundleIdentifier": "com.jesty.ios",
                "developerName": "Jesty",
                "subtitle": "Your music, on your server.",
                "localizedDescription": "Native client for a self-hosted Jesty music server.",
                "iconURL": (
                    f"https://raw.githubusercontent.com/{repo}/main/"
                    "jesty-ios/Jesty/Assets.xcassets/AppIcon.appiconset/icon-1024.png"
                ),
                "tintColor": "FA243C",
                "category": "music",
                "screenshots": [],
                "versions": [
                    {
                        "version": version,
                        "date": datetime.datetime.now(datetime.timezone.utc).strftime(
                            "%Y-%m-%dT%H:%M:%SZ"
                        ),
                        "localizedDescription": f"Jesty {version}",
                        "downloadURL": download_url,
                        "size": os.path.getsize(ipa_path),
                        "minOSVersion": "17.0",
                    }
                ],
            }
        ],
        "news": [],
    }
    os.makedirs(os.path.dirname(os.path.abspath(output_path)), exist_ok=True)
    with open(output_path, "w", encoding="utf-8") as handle:
        json.dump(source, handle, indent=2)
        handle.write("\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
