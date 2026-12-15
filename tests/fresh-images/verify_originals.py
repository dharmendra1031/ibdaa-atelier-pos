"""Prepare original website images for review. Never deploy or change a database."""
import argparse
import concurrent.futures
import hashlib
import io
import json
import re
import tempfile
import urllib.error
import urllib.request
import time
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent
BASE = "https://api.ibdaaatelier.com/storage/v1/object/public/"
MAX_BYTES = 25 * 1024 * 1024
MAX_PIXELS = 25_000_000
Image.MAX_IMAGE_PIXELS = MAX_PIXELS
MANIFEST_HASH = "334572ce33cc48b9d750046b5f5e58d8e0665a300841f208ec7e6fac1f81f8ea"
PHOTO_COUNT = 200

def manifest():
    raw = (ROOT / "original-images.txt").read_bytes().replace(b"\r\n", b"\n")
    if hashlib.sha256(raw).hexdigest() != MANIFEST_HASH:
        raise ValueError("Source manifest checksum mismatch")
    records = []
    for n, line in enumerate(raw.decode("ascii").splitlines(), 1):
        code, *images = line.split()
        if code != f"{n:03}" or not images:
            raise ValueError("Invalid product mapping")
        for order, token in enumerate(images, 1):
            if not re.fullmatch(r"[0-9]{13}-[a-z0-9]{6}", token):
                raise ValueError("Invalid original filename")
            name = f"product-{token}.webp"
            records.append(dict(product_code=f"IBD-WEB-{code}", display_order=order,
                primary_candidate=order == 1, filename=name, format="WEBP",
                source_url=BASE+"product-images/"+name))
    if n != 45 or len(records) != PHOTO_COUNT or len({r["filename"] for r in records}) != PHOTO_COUNT:
        raise ValueError("Unexpected catalogue image count")
    logo = "logo-1786403997815-rdpy2s.jpeg"
    records.append(dict(product_code=None, filename=logo, format="JPEG",
                        source_url=BASE+"category-images/"+logo))
    return records

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ValueError("Redirect refused")

def decode(data, expected):
    if not 0 < len(data) <= MAX_BYTES:
        raise ValueError("Image byte limit")
    with Image.open(io.BytesIO(data)) as img:
        if img.format != expected or img.width * img.height > MAX_PIXELS or getattr(img, "n_frames", 1) != 1:
            raise ValueError("Unexpected image format, size or frame count")
        width, height = img.size
        img.verify()
    with Image.open(io.BytesIO(data)) as img:
        img.load()
    return dict(bytes=len(data), width=width, height=height,
                sha256=hashlib.sha256(data).hexdigest())

def fetch_one(item, folder):
    result = dict(item)
    try:
        opener = urllib.request.build_opener(NoRedirect)
        request = urllib.request.Request(item["source_url"], headers={"User-Agent": "IBDAA-Development-Image-Review/1.0", "Accept": "image/webp,image/jpeg"})
        for attempt in range(3):
            try:
                with opener.open(request, timeout=15) as response:
                    expected_mime = "image/webp" if item["format"] == "WEBP" else "image/jpeg"
                    if response.status != 200 or response.headers.get_content_type() != expected_mime:
                        raise ValueError("Unexpected HTTP response or MIME")
                    data = response.read(MAX_BYTES + 1)
                break
            except (urllib.error.URLError, TimeoutError, ConnectionError) as error:
                if isinstance(error, urllib.error.HTTPError) and error.code not in (408,429,500,502,503,504):
                    raise
                if attempt == 2:
                    raise
                time.sleep(2 ** attempt)
        result.update(decode(data, item["format"]))
        (folder / item["filename"]).write_bytes(data)
        result["status"] = "verified_decode"
    except Exception as ex:
        result["status"] = "failed"
        result["error"] = f"{type(ex).__name__}: {str(ex)[:180]}"
    return result

def self_test():
    items = manifest()
    for fmt in ("WEBP", "JPEG"):
        buffer = io.BytesIO()
        Image.new("RGB", (12, 8), "red").save(buffer, format=fmt)
        data = buffer.getvalue()
        assert decode(data, fmt)["width"] == 12
        for bad, wrong_fmt in ((b"not an image", fmt), (data, "PNG"), (data[:10], fmt)):
            try:
                decode(bad, wrong_fmt)
            except Exception:
                pass
            else:
                raise AssertionError("Invalid image accepted")
    print(f"PASS: {len(items)} source records; synthetic decode and invalid-image rejection")

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return 0
    if args.output is None or args.output.exists():
        parser.error("Use a new output directory")
    items = manifest()
    args.output.mkdir(parents=True)
    folder = args.output / "originals"
    folder.mkdir()
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        rows = list(pool.map(lambda item: fetch_one(item, folder), items))
    valid = [r for r in rows if r["status"] == "verified_decode"]
    report = {"source_snapshot": "2026-12-14", "manifest_sha256": MANIFEST_HASH,
              "expected": len(items), "verified": len(valid),
              "failed": len(items)-len(valid), "total_bytes": sum(r["bytes"] for r in valid),
              "gallery_mapping_review_required": True, "records": rows}
    (args.output / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"Original image verification: {len(valid)}/{len(items)}; {report['total_bytes']} verified bytes")
    if len(valid) != len(items):
        # The JSON artifact is not always retained by the calling workflow.
        # Keep per-original diagnostics in CI logs without weakening verification.
        for row in rows:
            if row["status"] != "verified_decode":
                reason = str(row.get("error", "Unknown verification failure"))
                reason = " ".join(reason.split())[:180]
                print(f"Original verification failed: {row['filename']} | {reason}", flush=True)
        return 1
    # Candidate data only: not SQL or a publication approval.
    records = [dict(product_code=r["product_code"], image_path="uploads/ibdaa-seed/"+r["filename"],
                    display_order=r["display_order"], is_primary=r["primary_candidate"],
                    is_active=False, sha256=r["sha256"]) for r in valid if r["product_code"]]
    (args.output/"inactive-image-candidates.json").write_text(json.dumps(records, indent=2), encoding="utf-8")
    print(f"PASS: {PHOTO_COUNT} inactive image metadata candidates and 1 original logo; no database writes")
    return 0

if __name__ == "__main__":
    raise SystemExit(main())
