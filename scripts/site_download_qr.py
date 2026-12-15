"""Build or verify the direct Android download QR. Requires opencv-python."""
import argparse
import hashlib
import json
from pathlib import Path

import cv2

SITE = Path(__file__).resolve().parents[1] / "dev" / "v3"
IMAGE = SITE / "assets" / "android-download.png"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true", help="Regenerate from the default channel")
    args = parser.parse_args()
    manifest = json.loads((SITE / "release.json").read_text(encoding="utf-8"))
    url = manifest["channels"][manifest["defaultChannel"]]["android"]["url"]
    if args.write:
        params = cv2.QRCodeEncoder_Params()
        params.correction_level = cv2.QRCodeEncoder_CORRECT_LEVEL_M
        matrix = cv2.QRCodeEncoder_create(params).encode(url)
        padded = cv2.copyMakeBorder(matrix, 4, 4, 4, 4, cv2.BORDER_CONSTANT, value=255)
        pixels = cv2.resize(padded, None, fx=10, fy=10, interpolation=cv2.INTER_NEAREST)
        if cv2.QRCodeDetector().detectAndDecode(pixels)[0] != url:
            raise SystemExit("Generated QR failed to decode")
        if not cv2.imwrite(str(IMAGE), pixels):
            raise SystemExit("Cannot write QR")
    if cv2.QRCodeDetector().detectAndDecode(cv2.imread(str(IMAGE)))[0] != url:
        raise SystemExit("QR does not match release.json")
    stamp = Path(__file__).with_name("site_download_qr.sha256")
    digest = hashlib.sha256(IMAGE.read_bytes()).hexdigest()
    if args.write:
        stamp.write_bytes(f"{digest}  {url}\n".encode("utf-8"))
    if stamp.read_text(encoding="utf-8").strip() != f"{digest}  {url}":
        raise SystemExit("QR receipt is stale")
    print(url)
    print(hashlib.sha256(IMAGE.read_bytes()).hexdigest())


if __name__ == "__main__":
    main()
