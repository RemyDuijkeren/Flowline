"""Render the comparison sheets in docs/ to PNGs in docs/images/.

  alm-tool-comparison.md       -> images/alm-tool-comparison.png
  dev-loop-tool-comparison.md  -> images/dev-loop-tool-comparison.png

Usage: CHROME=<path to chrome or chrome-headless-shell> python docs/comparison-sheets.py
Needs ImageMagick (`magick`) on PATH to trim the screenshot.
"""
import html, os, re, subprocess, tempfile
from pathlib import Path

DOCS = Path(__file__).resolve().parent

def sections(md):
    """Numbered '## N. Title' sections as (title, rows); rows exclude the header and separator lines."""
    out = []
    for b in re.split(r"^## ", md, flags=re.M):
        m = re.match(r"(\d+)\. (.*)", b)
        if m:
            rows = [l for l in b.splitlines() if l.startswith("|")][2:]
            out.append((m.group(2), [[c.strip() for c in l.strip().strip("|").split(" | ")] for l in rows]))
    return out

def inline(t):
    t = html.escape(t, quote=False)
    t = re.sub(r"`([^`]+)`", r"<code>\1</code>", t)
    return t.replace("\\|", "|")

KIND = {"Standard": ("std", "&#10003;"), "Partial": ("part", "&#9680;"), "By extension": ("ext", "&#9998;"),
        "Not present": ("no", "&#10007;"), "?": ("unk", "?"), "Yes": ("std", "&#10003;"),
        "No": ("no", "&#10007;"), "Low": ("ext", "&#9888;"), "n/a": ("unk", "&ndash;")}

def cell(raw, flowline=False):
    m = re.match(r"(?:\*\*(.+?)\*\*|(n/a))(.*?)(?:<br>(.*))?$", raw)
    rating = m.group(1) or m.group(2)
    suffix, note = m.group(3).strip(), m.group(4) or ""
    cls, icon = KIND[rating]
    label = 'Not verified' if rating == '?' else html.escape(rating)
    tag = '<span class="road">ROADMAP</span>' if "roadmap" in suffix else ""
    return (f'<td class="c {cls}{" fl" if flowline else ""}"><div class="r"><span class="i">{icon}</span>'
            f'{label}{tag}</div><div class="n">{inline(note)}</div></td>')

def cap(raw):
    parts = raw.split("<br>")
    name = parts[0].replace("**", "")
    sub = parts[1] if len(parts) > 1 else ""
    return f'<td class="cap"><div class="cn">{inline(name)}</div><div class="cs">{inline(sub)}</div></td>'

def row(r):
    return "<tr>" + cap(r[0]) + "".join(cell(c, i == 0) for i, c in enumerate(r[1:])) + "</tr>"

def alm():
    (_, s1), (_, s2), (_, s3) = sections((DOCS / "alm-tool-comparison.md").read_text(encoding="utf-8"))
    assert len(s1) == len(s2) == 21, (len(s1), len(s2))
    key = lambda t: t.split("<br>")[0].replace("**", "").split()[:2]
    assert [key(r[0]) for r in s1] == [key(r[0]) for r in s2], "row order of section 1 and 2 differs"
    # Column order: Flowline, ALM4Dataverse, PP Pipelines, Hand-crafted, spkl, Daxif
    body = [row([a[0], b[1], a[1], a[2], a[3], b[2], b[3]]) for a, b in zip(s1, s2)]
    body.append('<tr class="sec"><td colspan="7">Not on the ALM4Dataverse sheet: what a developer-loop CLI adds</td></tr>')
    body += [row(r) for r in s3]
    head = [("Flowline CLI", "Git-based dev loop &middot; unmanaged-first", "flh"),
        ("ALM4Dataverse", "Shared automation &middot; config-driven", ""),
        ("Power Platform Pipelines", "In-product &middot; maker-driven", ""),
        ("Hand-crafted pipelines", "Azure DevOps / GitHub YAML", ""),
        ("spkl", "SparkleXrm task runner", ""),
        ("Daxif", "F# scripting framework", "")]
    return ("alm-tool-comparison", "Dataverse ALM: how Flowline CLI compares",
            "Flowline vs ALM4Dataverse, Power Platform Pipelines, hand-crafted pipelines, spkl and Daxif",
            "What the delivery team needs", head, body,
            "Rows 1 to 21: ALM4Dataverse, Power Platform Pipelines and hand-crafted ratings are transcribed from the ALM4Dataverse comparison sheet (commit 4419400); Flowline, spkl and Daxif ratings are ours, checked against each tool's source. "
            'Lower rows: all ratings are ours. "Not present" for managed environments means not required. Last checked 2026-12-05.')

def devloop():
    secs = sections((DOCS / "dev-loop-tool-comparison.md").read_text(encoding="utf-8"))
    body = []
    for title, rows in secs:
        body.append(f'<tr class="sec"><td colspan="7">{html.escape(title)}</td></tr>')
        body += [row(r) for r in rows]
    head = [("Flowline CLI", "Attribute- and annotation-driven", "flh"),
            ("PAC CLI", "Microsoft's command line", ""),
            ("Plugin Registration Tool", "Microsoft's Windows GUI", ""),
            ("spkl", "SparkleXrm task runner", ""),
            ("Daxif", "F# scripting framework", ""),
            ("PACX", "Greg.Xrm.Command CLI", "")]
    return ("dev-loop-tool-comparison", "Dataverse developer loop: how Flowline CLI compares",
            "Plugins, web resources and source control, from code to DEV: Flowline vs PAC CLI, Plugin Registration Tool, spkl, Daxif and PACX",
            "What the developer needs", head, body,
            "All ratings are ours, checked against each tool's source code or Microsoft Learn. "
            '"From source" rows rate a manual GUI or per-item command as Not present; the note names the manual route. Last checked 2026-12-05.')

CSS = """
*{box-sizing:border-box}body{margin:0;background:#fff;font-family:'Inter','Segoe UI',Roboto,Arial,sans-serif;color:#1f2933}
.wrap{width:1900px;padding:28px 32px 24px;border-top:6px solid #4729B2}
.top{display:flex;align-items:center;justify-content:space-between;margin-bottom:22px}
.title{font-size:28px;font-weight:700;color:#4729B2}.title small{display:block;font-size:15px;font-weight:500;color:#52606d;margin-top:4px}
.legend{display:flex;gap:10px}.lg{border-radius:20px;padding:6px 14px;font-size:13px;font-weight:600;border:1.5px solid}
table{width:100%;border-collapse:collapse;table-layout:fixed}
th{background:#1f2a44;color:#fff;text-align:left;padding:12px 10px;vertical-align:top;border-left:1px solid #2f3b57}
th.caph{width:250px}th .cn{color:#fff;font-size:15px}th .cs{color:#cbd2d9}th.flh{background:#4729B2}
.hn{font-size:15px;font-weight:700}.hs{font-size:11.5px;opacity:.8;margin-top:3px}
td{border-bottom:1px solid #e4e7eb;border-left:1px solid #e4e7eb;padding:8px 8px;vertical-align:middle}
td.cap{background:#f8f9fb}.cn{font-size:13.5px;font-weight:700;color:#1f2a44}.cs{font-size:11.5px;color:#616e7c;margin-top:2px}
td.c{text-align:center}.r{font-size:13px;font-weight:700;display:flex;align-items:center;justify-content:center;gap:5px}
.i{font-size:15px}.n{font-size:11px;color:#3e4c59;margin-top:3px;line-height:1.3}
code{font-family:'JetBrains Mono',Consolas,monospace;font-size:10.5px;background:rgba(0,0,0,.06);padding:0 3px;border-radius:3px}
.std{background:#e6f4ea}.std .r{color:#1e7b3a}
.part{background:#e8f0fe}.part .r{color:#1a56b8}
.ext{background:#fff4e0}.ext .r{color:#a15c00}
.no{background:#fde8e8}.no .r{color:#c0262d}
.unk{background:#f1f3f5}.unk .r{color:#7b8794}
td.fl{box-shadow:inset 3px 0 0 #4729B2,inset -3px 0 0 #4729B2}
tr:last-child td.fl{box-shadow:inset 3px 0 0 #4729B2,inset -3px 0 0 #4729B2,inset 0 -3px 0 #4729B2}
.road{font-size:9px;border:1px solid #1a56b8;color:#1a56b8;border-radius:8px;padding:0 5px;margin-left:4px;font-weight:700}
tr.sec td{background:#1f2a44;color:#fff;font-weight:700;font-size:14px;padding:10px 12px}
.foot{font-size:11.5px;color:#616e7c;margin-top:14px;line-height:1.5}
"""
legend = "".join(f'<span class="lg {c}"><span class="r" style="display:inline">{i} {t}</span></span>' for c, i, t in [
    ("std", "&#10003;", "Standard: configuration only"), ("part", "&#9680;", "Partial: built in, part of the need"),
    ("ext", "&#9998;", "By extension: you build it"), ("no", "&#10007;", "Not present"), ("unk", "?", "Not verified")])

def render(name, title, subtitle, capsub, head, body, foot):
    th = (f'<th class="caph"><div class="cn">Capability</div><div class="cs">{capsub}</div></th>'
          + "".join(f'<th class="{c}"><div class="hn">{n}</div><div class="hs">{s}</div></th>' for n, s, c in head))
    out = f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>{CSS}</style></head><body><div class="wrap">
<div class="top"><div class="title">{title}<small>{subtitle}</small></div>
<div class="legend">{legend}</div></div>
<table><thead><tr>{th}</tr></thead><tbody>{''.join(body)}</tbody></table>
<div class="foot">{foot}</div>
</div></body></html>"""
    with tempfile.TemporaryDirectory() as tmp:
        page, raw = Path(tmp) / "sheet.html", Path(tmp) / "raw.png"
        page.write_text(out, encoding="utf-8")
        # Tall fixed window, then trim: headless --screenshot has no full-page mode.
        subprocess.run([os.environ.get("CHROME", "chromium"), "--headless", "--hide-scrollbars", "--window-size=1900,6000",
                        f"--screenshot={raw}", page.as_uri()], check=True, capture_output=True)
        png = DOCS / "images" / f"{name}.png"
        subprocess.run(["magick", str(raw), "-trim", "+repage", str(png)], check=True)
        print(png)

for sheet in (alm, devloop):
    render(*sheet())
