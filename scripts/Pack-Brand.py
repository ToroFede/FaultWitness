"""Wrap the Avalonia BrandAssetTests PNG output in desktop icon containers."""
from pathlib import Path
from struct import pack
import sys

source = Path(sys.argv[1])
assets = Path(__file__).resolve().parents[1] / "src/FaultWitness.App/Assets"
assets.mkdir(exist_ok=True)
images = {int(p.stem): p.read_bytes() for p in source.glob("*.png")}
sizes = [16, 24, 32, 48, 64, 128, 256]
offset = 6 + 16 * len(sizes)
header = pack("<HHH", 0, 1, len(sizes))
for size in sizes:
    entry = images[size]
    header += pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(entry), offset)
    offset += len(entry)
(assets / "FaultWitness.ico").write_bytes(header + b"".join(images[size] for size in sizes))
chunks = b""
for size, key in [(16, b"icp4"), (32, b"icp5"), (64, b"icp6"), (128, b"ic07"), (256, b"ic08"), (512, b"ic09"), (1024, b"ic10")]:
    chunks += key + pack(">I", 8 + len(images[size])) + images[size]
(assets / "FaultWitness.icns").write_bytes(b"icns" + pack(">I", len(chunks) + 8) + chunks)
(assets / "FaultWitness.png").write_bytes(images[512])
