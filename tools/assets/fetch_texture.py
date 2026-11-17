#!/usr/bin/env python
"""Fetch the source files of ONE third-party texture asset into its git-ignored files/ folder (RG-147, ADR-037).

Doc: .planning/race-game/docs/thirdparty-assets-pipeline.md section 3.3. Rules enforced here:
  stdlib only; HTTPS only; fixed host allowlist (redirects too: every hop must be allowlisted);
  unique User-Agent; one asset per call, no crawling; every file is verified against the sha256 in manifest.json
  (a mismatch deletes the download and fails); a zip is only read member by member (the named member, size-capped),
  never extracted wholesale, never executed, no README is read.
CLI: python -X utf8 tools/assets/fetch_texture.py <asset-folder>        exit 0 all files present+verified, 1 otherwise.
Tests build a Policy for a local http.server stub; the CLI always uses DEFAULT_POLICY.
"""
import hashlib
import io
import json
import os
import sys
import urllib.error
import urllib.request
import zipfile
from urllib.parse import urlparse

USER_AGENT = "NightRacer-texture-fetch/1.0 (personal noncommercial project; single-asset fetch)"
# ambientCG redirects /get?file=... to a signed URL on its storage CDN (measured 2026-11-09), so that host is allowlisted too.
DEFAULT_HOSTS = ("polyhaven.com", "dl.polyhaven.org", "api.polyhaven.com", "ambientcg.com", "acg-download.struffelproductions.com")
MAX_REDIRECTS = 5
TIMEOUT_S = 60


class FetchError(Exception):
    pass


class Policy:
    def __init__(self, hosts=DEFAULT_HOSTS, https_only=True):
        self.hosts = tuple(hosts)
        self.https_only = https_only

    def check(self, url):
        u = urlparse(url)
        if self.https_only and u.scheme != "https":
            raise FetchError("only https URLs are allowed")
        if u.scheme not in ("https", "http"):
            raise FetchError("unsupported URL scheme")
        if not u.hostname or u.hostname not in self.hosts:
            raise FetchError("host %r is not on the allowlist" % (u.hostname,))


DEFAULT_POLICY = Policy()


class _CheckedRedirect(urllib.request.HTTPRedirectHandler):
    def __init__(self, policy):
        self.policy = policy
        self.max_redirections = MAX_REDIRECTS

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        self.policy.check(newurl)  # raises FetchError -> aborts the fetch
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def download(url, max_bytes, policy=DEFAULT_POLICY):
    """GET url into memory; aborts when more than max_bytes arrive. Returns bytes."""
    policy.check(url)
    opener = urllib.request.build_opener(_CheckedRedirect(policy))
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    try:
        with opener.open(req, timeout=TIMEOUT_S) as resp:
            buf = io.BytesIO()
            while True:
                chunk = resp.read(1 << 20)
                if not chunk:
                    break
                buf.write(chunk)
                if buf.tell() > max_bytes:
                    raise FetchError("download exceeds the expected size of %d bytes" % max_bytes)
            return buf.getvalue()
    except urllib.error.URLError as e:
        raise FetchError("request failed: %s" % type(e).__name__)


def sha256_bytes(b):
    return hashlib.sha256(b).hexdigest()


def read_zip_member(zip_bytes, member, max_bytes):
    """Return the bytes of exactly one named member; nothing else in the archive is read or written."""
    try:
        zf = zipfile.ZipFile(io.BytesIO(zip_bytes))
    except zipfile.BadZipFile:
        raise FetchError("archive is not a valid zip")
    info = next((i for i in zf.infolist() if i.filename == member), None)
    if info is None:
        raise FetchError("archive has no member %r" % member)
    if info.file_size > max_bytes:
        raise FetchError("archive member is larger than expected")
    with zf.open(info) as fh:
        data = fh.read(max_bytes + 1)
    if len(data) > max_bytes:
        raise FetchError("archive member is larger than expected")
    return data


def _dest(folder, rel):
    files_dir = os.path.realpath(os.path.join(folder, "files"))
    dest = os.path.realpath(os.path.join(folder, *rel.split("/")))
    if not dest.startswith(files_dir + os.sep):
        raise FetchError("path %r escapes the files/ folder" % rel)
    return dest


def fetch_asset(folder, policy=DEFAULT_POLICY, log=print):
    """Fetch+verify every files[] entry of <folder>/manifest.json. Returns (ok, failures list)."""
    folder = os.path.abspath(folder)
    with open(os.path.join(folder, "manifest.json"), "r", encoding="utf-8") as fh:
        m = json.load(fh)
    failures = []
    zips = {}  # archive url -> bytes, one download per archive
    for f in m["files"]:
        rel = f["path"]
        try:
            dest = _dest(folder, rel)
            if os.path.isfile(dest):
                with open(dest, "rb") as fh:
                    have = sha256_bytes(fh.read())
                if have == f["sha256"]:
                    log("have  %s" % rel)
                    continue
                raise FetchError("exists but sha256 differs from the manifest; not overwritten")
            if "url" not in f:
                raise FetchError("missing locally and the manifest gives no url")
            if "archive_member" in f:
                if f["url"] not in zips:
                    zips[f["url"]] = download(f["url"], 1 << 30, policy)
                    if sha256_bytes(zips[f["url"]]) != f["archive_sha256"]:
                        del zips[f["url"]]
                        raise FetchError("archive sha256 differs from the manifest")
                data = read_zip_member(zips[f["url"]], f["archive_member"], f["bytes"] * 2)
            else:
                data = download(f["url"], f["bytes"] * 2, policy)
            if sha256_bytes(data) != f["sha256"] or len(data) != f["bytes"]:
                raise FetchError("downloaded bytes do not match sha256/bytes in the manifest; discarded")
            os.makedirs(os.path.dirname(dest), exist_ok=True)
            tmp = dest + ".part"
            with open(tmp, "wb") as fh:
                fh.write(data)
            os.replace(tmp, dest)
            log("fetched %s (%d bytes)" % (rel, len(data)))
        except FetchError as e:
            failures.append((rel, str(e)))
            log("FAIL  %s: %s" % (rel, e))
    return (not failures), failures


def main(argv):
    if len(argv) != 2:
        print("usage: fetch_texture.py <asset-folder>   (one asset per call)", file=sys.stderr)
        return 1
    ok, _ = fetch_asset(argv[1])
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
