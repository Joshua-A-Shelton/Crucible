#!/usr/bin/env python3
"""Makes the manual into one PDF: docs/manual/CrucibleManual.pdf.

Stitches docs/manual's pages, in reading order, into one HTML file
(build/manual/CrucibleManual.html), with links between pages kept as links
inside the document, then prints it to PDF with a Chromium-based browser
(Edge, Chrome, or Chromium) without a window. Without one, it writes the
HTML only: print that from any browser, or copy it to a machine that has
one. The PDF is checked in, beside the pages, for readers without the
tools: run this again after changing the manual. Run it by hand:

    python3 scripts/make_manual_pdf.py [--browser <path>]

Needs only Python's standard library. Its Markdown reader handles what the
manual uses (headings, paragraphs, lists, tables, code blocks, quotes,
links, bold, italics), not all of Markdown; a new page must be added to
ORDER, or it stops and says so.
"""
import argparse
import html
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
MANUAL = ROOT / "docs" / "manual"
OUT = ROOT / "build" / "manual"

# The pages, in reading order.
ORDER = [
    "README.md",
    "overview.md", "entities-and-components.md", "systems-and-the-frame.md",
    "scenes-prefabs-and-saves.md", "assets.md", "game-code.md",
    "reference/scenes.md", "reference/rendering.md", "reference/animation.md",
    "reference/audio.md", "reference/physics.md", "reference/physics-2d.md",
    "reference/rendering-2d.md", "reference/foliage.md", "reference/particles.md",
    "reference/tilemaps.md",
    "plugins.md", "editor-extensions.md",
    "input.md", "ui.md", "materials-and-rendering.md", "packaging-and-shipping.md",
    "mods.md", "debugging-and-profiling.md",
]


def anchor(page):
    return "page-" + re.sub(r"[^a-z0-9]+", "-", page.lower().removesuffix(".md"))


def slug(text):
    return re.sub(r"[^a-z0-9]+", "-", re.sub(r"<[^>]+>", "", text).lower()).strip("-")


def inline(text, page):
    codes = []

    def keep(m):
        codes.append("<code>" + html.escape(m.group(1)) + "</code>")
        return f"\x00{len(codes) - 1}\x00"
    s = re.sub(r"`([^`]*)`", keep, text)
    s = html.escape(s, quote=False)

    def link(m):
        label, target = m.group(1), m.group(2)
        if re.match(r"[a-z]+://", target):
            return f'<a href="{html.escape(target)}">{label}</a>'
        path, _, frag = target.partition("#")
        if path.endswith(".md"):
            resolved = str((Path(page).parent / path)).replace("\\", "/")
            resolved = re.sub(r"[^/]+/\.\./", "", resolved)
            return f'<a href="#{anchor(resolved)}">{label}</a>'
        return label  # a source path: plain text in print
    s = re.sub(r"\[([^\]]+)\]\(([^)\s]+)\)", link, s)
    s = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", s)
    s = re.sub(r"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", r"<em>\1</em>", s)
    return re.sub(r"\x00(\d+)\x00", lambda m: codes[int(m.group(1))], s)


def convert(text, page):
    lines = text.replace("\r\n", "\n").split("\n")
    # The reference markers, outside code blocks (the README shows them inside one).
    kept, fenced = [], False
    for l in lines:
        if l.startswith("```"):
            fenced = not fenced
        if fenced or not re.fullmatch(r"\s*<!-- /?reference[^>]*-->\s*", l):
            kept.append(l)
    lines = kept
    out = []
    i = 0
    para = []

    def flush():
        if para:
            out.append("<p>" + inline(" ".join(para), page) + "</p>")
            para.clear()

    while i < len(lines):
        line = lines[i]
        if line.startswith("```"):
            flush()
            lang = line[3:].strip()
            i += 1
            code = []
            while i < len(lines) and not lines[i].startswith("```"):
                code.append(lines[i])
                i += 1
            i += 1
            out.append(f'<pre class="{html.escape(lang)}"><code>' + html.escape("\n".join(code)) + "</code></pre>")
            continue
        m = re.match(r"(#{1,6}) (.*)", line)
        if m:
            flush()
            level = len(m.group(1))
            body = inline(m.group(2), page)
            ident = anchor(page) if level == 1 else anchor(page) + "--" + slug(body)
            out.append(f'<h{level} id="{ident}">{body}</h{level}>')
            i += 1
            continue
        if line.startswith("|") and i + 1 < len(lines) and re.match(r"\|[-:| ]+\|$", lines[i + 1].strip()):
            flush()
            def cells(row):
                row = row.strip().strip("|")
                return [c.strip() for c in re.split(r"(?<!\\)\|(?=(?:[^`]*`[^`]*`)*[^`]*$)", row)]
            head = cells(line)
            i += 2
            rows = []
            while i < len(lines) and lines[i].startswith("|"):
                rows.append(cells(lines[i]))
                i += 1
            t = ["<table><thead><tr>" + "".join(f"<th>{inline(c, page)}</th>" for c in head) + "</tr></thead><tbody>"]
            for r in rows:
                t.append("<tr>" + "".join(f"<td>{inline(c, page)}</td>" for c in r) + "</tr>")
            t.append("</tbody></table>")
            out.append("".join(t))
            continue
        if line.startswith(">"):
            flush()
            quote = []
            while i < len(lines) and lines[i].startswith(">"):
                quote.append(lines[i][1:].lstrip())
                i += 1
            out.append("<blockquote>" + convert("\n".join(quote), page) + "</blockquote>")
            continue
        if re.match(r"\s*([-*]|\d+\.) ", line):
            flush()
            block = []
            while i < len(lines) and (re.match(r"\s*([-*]|\d+\.) ", lines[i]) or (lines[i].startswith("  ") and lines[i].strip())
                                      or (not lines[i].strip() and i + 1 < len(lines) and re.match(r"\s+\S|\s*([-*]|\d+\.) ", lines[i + 1]))):
                block.append(lines[i])
                i += 1
            out.append(list_html(block, page))
            continue
        if not line.strip():
            flush()
            i += 1
            continue
        para.append(line.strip())
        i += 1
    flush()
    return "\n".join(out)


def list_html(block, page):
    first = block[0]
    indent = len(first) - len(first.lstrip())
    ordered = bool(re.match(r"\s*\d+\.", first))
    start = re.match(r"\s*(\d+)\.", first)
    tag = "ol" if ordered else "ul"
    attr = f' start="{start.group(1)}"' if start and start.group(1) != "1" else ""
    items = []
    for line in block:
        lead = len(line) - len(line.lstrip())
        if lead == indent and re.match(r"\s*([-*]|\d+\.) ", line):
            items.append([re.sub(r"^\s*([-*]|\d+\.) ", "", line)])
        else:
            items[-1].append(line[indent:] if line.strip() else "")
    body = []
    for item in items:
        text = item[0]
        rest = item[1:]
        # continuation lines at the item's text indent join it; deeper blocks are converted
        joined = [text]
        k = 0
        while k < len(rest) and rest[k].strip() and not re.match(r"\s*([-*]|\d+\.) ", rest[k]) and not rest[k].lstrip().startswith("```"):
            joined.append(rest[k].strip())
            k += 1
        inner = "\n".join(l[2:] if l.startswith("  ") else l for l in rest[k:])
        nested = dedent(inner)
        body.append("<li>" + inline(" ".join(joined), page) + (convert(nested, page) if nested.strip() else "") + "</li>")
    return f"<{tag}{attr}>" + "".join(body) + f"</{tag}>"


def dedent(text):
    lines = [l for l in text.split("\n")]
    widths = [len(l) - len(l.lstrip()) for l in lines if l.strip()]
    w = min(widths) if widths else 0
    return "\n".join(l[w:] for l in lines)


css = """
@page { size: A4; margin: 20mm 18mm 22mm 18mm; }
body { font-family: "Segoe UI", "Noto Sans", sans-serif; font-size: 10pt; line-height: 1.45; color: #1a1a1a; }
section { page-break-before: always; }
section:first-of-type { page-break-before: avoid; }
h1 { font-size: 22pt; border-bottom: 2px solid #c8501e; padding-bottom: 4pt; margin-top: 0; }
h2 { font-size: 15pt; margin-top: 18pt; page-break-after: avoid; }
h3 { font-size: 12pt; margin-top: 14pt; page-break-after: avoid; }
code { font-family: "Cascadia Mono", Consolas, monospace; font-size: 8.8pt; background: #f2f2f2; padding: 0 2pt; border-radius: 2pt; }
pre { background: #f6f6f4; border: 1px solid #ddd; border-radius: 3pt; padding: 6pt 8pt; white-space: pre-wrap; word-break: break-word; page-break-inside: avoid; }
pre code { background: none; padding: 0; font-size: 8.4pt; }
table { border-collapse: collapse; width: 100%; margin: 8pt 0; font-size: 8.8pt; page-break-inside: auto; }
tr { page-break-inside: avoid; }
th, td { border: 1px solid #ccc; padding: 3pt 5pt; vertical-align: top; text-align: left; }
th { background: #eee; }
td code, th code { overflow-wrap: break-word; }
blockquote { margin: 6pt 0; padding: 2pt 10pt; border-left: 3px solid #c8501e; color: #444; }
a { color: #a8401a; text-decoration: none; }
.title { text-align: center; padding-top: 70mm; page-break-after: always; }
.title h1 { border: none; font-size: 34pt; }
.title p { font-size: 13pt; color: #555; }
"""



def find_browser():
    """A Chromium-based browser that can print to PDF without a window."""
    for name in ("msedge", "microsoft-edge", "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "chrome"):
        if found := shutil.which(name):
            return found
    for folder in (os.environ.get("ProgramFiles(x86)"), os.environ.get("ProgramFiles"), os.environ.get("LOCALAPPDATA")):
        if not folder:
            continue
        for rel in (r"Microsoft\Edge\Application\msedge.exe", r"Google\Chrome\Application\chrome.exe"):
            if (path := Path(folder) / rel).exists():
                return str(path)
    return None


def version():
    """Crucible's version, the last commit's date, and its hash, for the title page."""
    text = (ROOT / "CMakeLists.txt").read_text(encoding="utf-8")
    number = m.group(1) if (m := re.search(r"project\(Crucible\s+VERSION\s+([0-9.]+)", text)) else "?"
    try:
        commit = " · ".join(subprocess.run(["git", "-C", str(ROOT), "log", "-1", "--format=%cs %h"],
                                          capture_output=True, text=True, check=True).stdout.split())
    except (OSError, subprocess.CalledProcessError):
        commit = ""
    return f"Crucible {number}" + (f" · {commit}" if commit else "")


def main():
    parser = argparse.ArgumentParser(description="Makes the manual into one PDF.")
    parser.add_argument("--browser", help="a Chromium-based browser to print with (found on the PATH otherwise)")
    args = parser.parse_args()

    missing = sorted(p.relative_to(MANUAL).as_posix() for p in MANUAL.rglob("*.md")
                     if p.relative_to(MANUAL).as_posix() not in ORDER)
    if missing:
        sys.exit(f"Pages missing from ORDER in {Path(__file__).name}: {', '.join(missing)}")

    sections = [f"<section>{convert((MANUAL / page).read_text(encoding='utf-8'), page)}</section>" for page in ORDER]
    doc = f"""<!DOCTYPE html><html><head><meta charset="utf-8"><title>The Crucible manual</title><style>{css}</style></head>
<body><div class="title"><h1>The Crucible manual</h1><p>{html.escape(version())}</p></div>
{"".join(sections)}</body></html>"""
    OUT.mkdir(parents=True, exist_ok=True)
    page = OUT / "CrucibleManual.html"
    page.write_text(doc, encoding="utf-8")
    print(f"Wrote {page}")

    browser = args.browser or find_browser()
    if not browser:
        print("No Edge, Chrome, or Chromium found (or give --browser): print the HTML to PDF from a browser")
        return
    pdf = MANUAL / "CrucibleManual.pdf"
    subprocess.run([browser, "--headless", "--disable-gpu", "--no-pdf-header-footer",
                    f"--print-to-pdf={pdf}", page.resolve().as_uri()],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    print(f"Wrote {pdf}")


if __name__ == "__main__":
    main()
