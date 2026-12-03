"""Yayım klasörünün boyut dökümünü yazar: python scripts/boyut-dokumu.py <klasör> [satır]"""
import sys
from pathlib import Path

root = Path(sys.argv[1])
limit = int(sys.argv[2]) if len(sys.argv) > 2 else 25
files = sorted(((f.stat().st_size, f.relative_to(root).as_posix()) for f in root.rglob("*") if f.is_file()), reverse=True)
total = sum(size for size, _ in files)
print(f"{root}: {len(files)} dosya, {total / 1048576:.1f} MB")
for size, name in files[:limit]:
    print(f"  {size / 1048576:8.2f} MB  {name}")
if len(files) > limit:
    print(f"  {sum(s for s, _ in files[limit:]) / 1048576:8.2f} MB  (diğer {len(files) - limit} dosya)")
