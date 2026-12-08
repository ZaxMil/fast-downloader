"""Report actual compressed APK sizes and verify heavy media payload is absent in Lite."""
from collections import Counter
from pathlib import Path
from zipfile import ZipFile

DIST = Path("dist")
LITE = DIST / "FluxGet-Lite-0.2.0-alpha.3-arm64.apk"
FULL = DIST / "FluxGet-Full-0.2.0-alpha.3-arm64.apk"
DEBUG = Path("app/build/outputs/apk/full/debug/app-full-debug.apk")
BASELINE = 83_121_807  # published alpha.2 APK, bytes

def inspect(path):
    groups = Counter()
    with ZipFile(path) as apk:
        files = {entry.filename: entry.compress_size for entry in apk.infolist()}
        for name, size in files.items():
            group = ("Native libraries" if name.startswith("lib/") else
                     "Assets" if name.startswith("assets/") else
                     "DEX code" if name.endswith(".dex") else
                     "Resources" if name.startswith("res/") or name == "resources.arsc"
                     else "Other")
            groups[group] += size
    return groups, files

def mb(n):
    return f"{n / 1_000_000:.2f} MB"

reports = {name: inspect(path) for name, path in
           [("Lite", LITE), ("Full optimized", FULL), ("Full debug reference", DEBUG)]}
lite_names = reports["Lite"][1]
full_names = reports["Full optimized"][1]
# Match common bundled Python/FFmpeg/yt-dlp payload names without relying on exact versions.
def media_payload(name):
    return name.startswith(("lib/", "assets/")) and any(
        token in name.lower() for token in ("python", "ffmpeg", "ffprobe", "yt-dlp", "youtubedl", "yt_dlp"))
assert not any(media_payload(name) for name in lite_names), "Lite contains a heavy media payload"
assert any(media_payload(name) for name in full_names), "Full media payload is missing"
assert LITE.stat().st_size < FULL.stat().st_size, "Lite must be smaller than Full"
lines = ["# Measured Android APK sizes", "", "| Build | APK bytes | MB |", "|---|---:|---:|",
         f"| Previous published alpha.2 | {BASELINE:,} | {mb(BASELINE)} |"]
for name, path in [("Lite", LITE), ("Full optimized", FULL), ("Full debug reference", DEBUG)]:
    n = path.stat().st_size
    lines.append(f"| {name} | {n:,} | {mb(n)} |")
lines += ["", f"Lite reduction versus alpha.2: {(1-LITE.stat().st_size/BASELINE)*100:.1f}%.",
          f"Full reduction versus alpha.2: {(1-FULL.stat().st_size/BASELINE)*100:.1f}%.",
          "", "Compressed ZIP entry totals (APK signatures/alignment overhead excluded):", "",
          "| Component | Lite | Full optimized | Full debug reference |", "|---|---:|---:|---:|"]
for group in ("Native libraries", "Assets", "DEX code", "Resources", "Other"):
    lines.append("| " + group + " | " + " | ".join(mb(x[0][group]) for x in reports.values()) + " |")
lines += ["", "Largest entries in Full optimized:", ""]
for name, size in sorted(full_names.items(), key=lambda x: x[1], reverse=True)[:12]:
    lines.append(f"- `{name}`: {mb(size)}")
lines += ["", "These are download APK sizes, not installed storage or RAM usage.",
          "No physical device runtime tests are implied by this report."]
report = "\n".join(lines) + "\n"
(DIST / "size-report.md").write_text(report, encoding="utf-8")
print(report)
