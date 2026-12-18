"""Render the tracked JSON reports into a portable, offline HTML page."""
import argparse
import json
import tempfile
import webbrowser
from pathlib import Path


def load_report(path):
    report = json.loads(path.read_text(encoding="utf-8"))
    if report["schemaVersion"] != 1:
        raise ValueError(f"{path}: unsupported report version")

    for name in ("site", "product", "version", "started", "inputDigest", "machine"):
        if not report.get(name):
            raise ValueError(f"{path}: missing {name}")

    machine = report["machine"]
    for name in ("kind", "cpu", "logicalCPUs", "ramGiB", "gpu", "os", "architecture", "limits"):
        if name not in machine:
            raise ValueError(f"{path}: missing machine.{name}")

    for name in ("cpuCount", "memoryGiB", "diskGiB", "gpu"):
        if name not in machine["limits"]:
            raise ValueError(f"{path}: missing machine.limits.{name}")

    if report.get("reference") and not report["reference"].get("source"):
        raise ValueError(f"{path}: independent reference needs a source")

    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--open", action="store_true", help="Open the report in your browser")
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    reports = [load_report(path) for path in sorted((root / "reports").glob("*.json"))]
    products = json.loads((root / "products.json").read_text(encoding="utf-8"))
    data = json.dumps(dict(reports=reports, products=products), allow_nan=False)
    template = (root / "report.html").read_text(encoding="utf-8")
    output = Path(tempfile.mkdtemp(prefix="echo-benchmarks-")) / "index.html"
    output.write_text(template.replace("/*REPORTS*/", data.replace("<", r"\u003c")), encoding="utf-8")
    print(output)
    if args.open:
        webbrowser.open(output.as_uri())


if __name__ == "__main__":
    main()
