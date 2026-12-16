#!/usr/bin/env python3
"""Build the Tauri updater manifest (latest.json) from a GitHub release.

Environment:
  GH_TOKEN / GITHUB_TOKEN  token with contents:write on the repository
  GH_REPO / GITHUB_REPOSITORY  owner/repo holding the release
  TAG                      release tag (for example v1.0.0)
  VERSION                  version written in the manifest (defaults to the tag
                           without a leading v or desktop-v prefix)

The script is a no-op when the release has no signed updater bundles (for
example when TAURI_SIGNING_PRIVATE_KEY is not configured), so a release without
updater artifacts still succeeds.
"""

import json
import os
import sys
import urllib.error
import urllib.request
from datetime import datetime, timezone

# The plain {os}-{arch} key is what installs look up first; the suffixed keys
# let Tauri pick the bundle format the app was installed with.
PLATFORMS = [
    ("darwin-aarch64", "Jesty_{v}_aarch64.app.tar.gz"),
    ("darwin-aarch64-app", "Jesty_{v}_aarch64.app.tar.gz"),
    ("darwin-x86_64", "Jesty_{v}_x64.app.tar.gz"),
    ("darwin-x86_64-app", "Jesty_{v}_x64.app.tar.gz"),
    ("windows-x86_64", "Jesty_{v}_x64-setup.exe"),
    ("windows-x86_64-nsis", "Jesty_{v}_x64-setup.exe"),
    ("windows-x86_64-msi", "Jesty_{v}_x64_en-US.msi"),
    ("linux-x86_64", "Jesty_{v}_amd64.AppImage"),
    ("linux-x86_64-appimage", "Jesty_{v}_amd64.AppImage"),
    ("linux-x86_64-deb", "Jesty_{v}_amd64.deb"),
    ("linux-aarch64", "Jesty_{v}_aarch64.AppImage"),
    ("linux-aarch64-appimage", "Jesty_{v}_aarch64.AppImage"),
    ("linux-aarch64-deb", "Jesty_{v}_arm64.deb"),
]


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        # The API answers an asset request with a 302 to a pre-signed CDN URL.
        # Following it automatically would forward the GitHub token to that
        # third-party host, so stop and read the Location instead.
        return None


def main():
    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
    repo = os.environ.get("GH_REPO") or os.environ.get("GITHUB_REPOSITORY")
    tag = os.environ.get("TAG") or os.environ.get("GITHUB_REF_NAME")
    if not token or not repo or not tag:
        sys.exit("GH_TOKEN, GH_REPO and TAG are required")

    version = os.environ.get("VERSION") or tag
    for prefix in ("desktop-v", "v"):
        if version.startswith(prefix):
            version = version[len(prefix):]
            break

    api = "https://api.github.com/repos/" + repo

    def call(url, method="GET", data=None, accept="application/vnd.github+json"):
        request = urllib.request.Request(url, data=data, method=method)
        request.add_header("Authorization", "Bearer " + token)
        request.add_header("Accept", accept)
        request.add_header("User-Agent", "jesty-release")
        if data is not None:
            request.add_header("Content-Type", "application/octet-stream")
        return urllib.request.urlopen(request)

    def read_asset(url):
        request = urllib.request.Request(url)
        request.add_header("Authorization", "Bearer " + token)
        request.add_header("Accept", "application/octet-stream")
        request.add_header("User-Agent", "jesty-release")
        opener = urllib.request.build_opener(NoRedirect)
        try:
            return opener.open(request).read()
        except urllib.error.HTTPError as error:
            if error.code not in (301, 302, 303, 307, 308):
                raise
            location = error.headers["Location"]
        # The CDN URL is already signed; fetch it without the token.
        with urllib.request.urlopen(location) as response:
            return response.read()

    release = json.load(call(api + "/releases/tags/" + tag))
    assets = {asset["name"]: asset for asset in release["assets"]}

    platforms = {}
    for platform, pattern in PLATFORMS:
        name = pattern.format(v=version)
        asset = assets.get(name)
        signature = assets.get(name + ".sig")
        if asset is None or signature is None:
            print("Skipping " + platform + ": " + name + " is not in the release.")
            continue
        signature_text = read_asset(signature["url"]).decode().strip()
        platforms[platform] = {
            "signature": signature_text,
            "url": asset["browser_download_url"],
        }

    if not platforms:
        print("No signed updater bundles found; not writing latest.json.")
        return

    manifest = {
        "version": version,
        "notes": release.get("body") or "",
        "pub_date": datetime.now(timezone.utc)
        .isoformat(timespec="milliseconds")
        .replace("+00:00", "Z"),
        "platforms": platforms,
    }

    existing = assets.get("latest.json")
    if existing is not None:
        call(api + "/releases/assets/" + str(existing["id"]), method="DELETE")

    call(
        release["upload_url"].split("{")[0] + "?name=latest.json",
        method="POST",
        data=json.dumps(manifest, indent=2).encode(),
    )
    print("latest.json written for: " + ", ".join(sorted(platforms)))


if __name__ == "__main__":
    main()
