"""Combines docs/en/*.md into one PDF (docs/en/architecture-homework.pdf) using Microsoft Edge.

Supports the Markdown subset used in these docs: headings, paragraphs, lists, tables,
fenced code, images, links, bold, italics and inline code.
Run: python docs/tools/build_pdf.py
"""
import html
import os
import re
import subprocess
import tempfile

DOCS = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "en"))
PAGES = ["README.md", "01-current-architecture.md", "02-target-architecture.md", "03-order-flow.md",
         "04-code-walkthrough.md", "05-migration-and-improvements.md"]
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"

CSS = """
body { font-family: 'Segoe UI', Helvetica, Arial, sans-serif; color: #111827; font-size: 10.5pt; line-height: 1.5; margin: 0; }
h1 { font-size: 20pt; border-bottom: 2px solid #2563eb; padding-bottom: 4px; margin-top: 0; }
h2 { font-size: 14pt; margin-top: 20px; color: #1e3a8a; }
h3 { font-size: 11.5pt; margin-top: 14px; }
.page { page-break-after: always; }
.page:last-child { page-break-after: auto; }
img { max-width: 100%; display: block; margin: 10px auto 2px; page-break-inside: avoid; }
p.caption { text-align: center; color: #4b5563; font-size: 9pt; margin-top: 2px; }
table { border-collapse: collapse; width: 100%; margin: 8px 0; font-size: 9.5pt; page-break-inside: avoid; }
th, td { border: 1px solid #d1d5db; padding: 4px 6px; text-align: left; vertical-align: top; }
th { background: #eff6ff; }
code { font-family: Consolas, monospace; font-size: 9pt; background: #f3f4f6; padding: 0 3px; border-radius: 3px; }
pre { background: #f3f4f6; padding: 8px 10px; border-radius: 6px; font-size: 8.5pt; page-break-inside: avoid; white-space: pre-wrap; }
pre code { background: none; padding: 0; }
a { color: #2563eb; text-decoration: none; }
hr { display: none; }
.nav { display: none; }
"""


def inline(text):
    parts = re.split(r"(`[^`]+`)", text)
    out = []
    for part in parts:
        if part.startswith("`") and part.endswith("`") and len(part) > 1:
            out.append(f"<code>{html.escape(part[1:-1])}</code>")
            continue
        p = html.escape(part, quote=False)
        p = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", p)
        p = re.sub(r"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])", r"<em>\1</em>", p)
        p = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", lambda m: link(m.group(1), m.group(2)), p)
        out.append(p)
    return "".join(out)


def link(label, target):
    if target.endswith(".md"):
        return f'<a href="#{target[:-3]}">{label}</a>'
    if not target.startswith("http"):
        return label
    return f'<a href="{target}">{label}</a>'


def convert(md, page_id):
    lines = md.splitlines()
    out, i = [f'<section class="page" id="{page_id}">'], 0
    while i < len(lines):
        line = lines[i]
        if line.startswith("```"):
            block = []
            i += 1
            while not lines[i].startswith("```"):
                block.append(lines[i])
                i += 1
            out.append(f"<pre><code>{html.escape(chr(10).join(block))}</code></pre>")
        elif m := re.match(r"^(#{1,3}) (.*)", line):
            level = len(m.group(1))
            out.append(f"<h{level}>{inline(m.group(2))}</h{level}>")
        elif m := re.match(r"^!\[([^\]]*)\]\(([^)]+)\)", line):
            src = "file:///" + os.path.join(DOCS, m.group(2)).replace("\\", "/")
            out.append(f'<img src="{src}" alt="{html.escape(m.group(1))}">')
        elif line.startswith("|"):
            rows = []
            while i < len(lines) and lines[i].startswith("|"):
                rows.append([c.strip() for c in lines[i].strip("|").split("|")])
                i += 1
            i -= 1
            head = "".join(f"<th>{inline(c)}</th>" for c in rows[0])
            body = "".join("<tr>" + "".join(f"<td>{inline(c)}</td>" for c in r) + "</tr>" for r in rows[2:])
            out.append(f"<table><thead><tr>{head}</tr></thead><tbody>{body}</tbody></table>")
        elif re.match(r"^(\* |\d+\. )", line):
            ordered = bool(re.match(r"^\d+\. ", line))
            tag = "ol" if ordered else "ul"
            items = []
            while i < len(lines) and re.match(r"^(\* |\d+\. )", lines[i]):
                items.append(re.sub(r"^(\* |\d+\. )", "", lines[i]))
                i += 1
            i -= 1
            out.append(f"<{tag}>" + "".join(f"<li>{inline(t)}</li>" for t in items) + f"</{tag}>")
        elif line.startswith("---"):
            out.append("<hr>")
        elif line.startswith("Previous:") or line.startswith("Next:"):
            pass
        elif line.startswith("*Figure"):
            out.append(f'<p class="caption">{inline(line.strip("*"))}</p>')
        elif line.strip():
            para = [line]
            while i + 1 < len(lines) and lines[i + 1].strip() and not re.match(r"^(#|!\[|\||\* |\d+\. |```|---)", lines[i + 1]):
                i += 1
                para.append(lines[i])
            out.append(f"<p>{inline(' '.join(para))}</p>")
        i += 1
    out.append("</section>")
    return "\n".join(out)


def main():
    sections = []
    for page in PAGES:
        with open(os.path.join(DOCS, page), encoding="utf-8") as f:
            sections.append(convert(f.read(), page[:-3]))
    doc = f"<!doctype html><html><head><meta charset='utf-8'><title>Architecture homework</title><style>{CSS}</style></head><body>{''.join(sections)}</body></html>"
    tmp = os.path.join(tempfile.gettempdir(), "restapiplus-docs")
    os.makedirs(tmp, exist_ok=True)
    source = os.path.join(tmp, "docs.html")
    with open(source, "w", encoding="utf-8") as f:
        f.write(doc)
    target = os.path.join(DOCS, "architecture-homework.pdf")
    # A separate profile forces a fresh Edge process that waits until the PDF is written.
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--allow-file-access-from-files",
                    f"--user-data-dir={os.path.join(tmp, 'profile')}", "--no-pdf-header-footer",
                    f"--print-to-pdf={target}", "file:///" + source.replace("\\", "/")],
                   check=True, capture_output=True, timeout=120)
    print("PDF written to", target)


if __name__ == "__main__":
    main()
