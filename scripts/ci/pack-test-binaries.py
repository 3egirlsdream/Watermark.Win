"""Transport the desktop test output trees once, including private copies used by the font probes."""
import hashlib
import json
import shutil
import stat
import sys
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

OUTPUTS = tuple(Path(project, "bin/Release/net10.0") for project in (
    "Watermark.Avalonia.Tests", "Watermark.Shared/Tests", "Watermark.Workspace.Tests"
))


def pack(archive):
    copies = {}
    sources = {}
    with ZipFile(archive, "w", ZIP_DEFLATED, compresslevel=1) as bundle:
        for directory in OUTPUTS:
            if not directory.is_dir():
                raise FileNotFoundError(directory)
            for path in sorted(directory.rglob("*")):
                if path.is_file():
                    name = path.as_posix()
                    with path.open("rb") as stream:
                        digest = hashlib.file_digest(stream, "sha256").digest()
                    key = digest, stat.S_IMODE(path.stat().st_mode)
                    if key in sources:
                        copies[name] = sources[key]
                    else:
                        bundle.write(path, name)
                        sources[key] = name
        bundle.writestr("copies.json", json.dumps(copies))


def unpack(archive):
    with ZipFile(archive) as bundle:
        def output(name):
            path = Path(name)
            if ".." in path.parts or not any(path.is_relative_to(root) for root in OUTPUTS):
                raise ValueError(f"Unexpected test output path: {name}")
            path.parent.mkdir(parents=True, exist_ok=True)
            return path

        for entry in bundle.infolist():
            if entry.filename != "copies.json":
                path = output(entry.filename)
                with bundle.open(entry) as src, path.open("wb") as dst:
                    shutil.copyfileobj(src, dst)
                path.chmod(stat.S_IMODE(entry.external_attr >> 16))
        for name, original in json.loads(bundle.read("copies.json")).items():
            shutil.copy2(output(original), output(name))


if __name__ == "__main__":
    {"pack": pack, "unpack": unpack}[sys.argv[1]](sys.argv[2])
