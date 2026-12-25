#!/usr/bin/env python3
"""Opens the offline tutorial in the PC's own Edge, without a window, and looks at the result.

The page must fit on a desktop, a tablet, and a phone, load nothing from anywhere, keep its links working,
have readable text, and use the same button names as the real programs.
"""
import html
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from cs_tools import NO_WIN, repo  # noqa: E402

PAGE = repo("MuseBridge", "MuseBridge-Tutorial.html")
EDGE = next((p for p in (
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
) if os.path.isfile(p)), None)
WIDTHS = (1200, 768, 375)

# Runs inside the page and reports what a careful reader would notice.
PROBE = r"""
<script>
addEventListener("load", function () {
  var problems = [], wide = document.documentElement.clientWidth;
  function say(what, e) { problems.push(what + ": " + (e.textContent || "").trim().replace(/\s+/g, " ").slice(0, 70)); }
  function light(c) {
    return [0, 1, 2].map(function (i) { var v = c[i] / 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); })
      .reduce(function (sum, v, i) { return sum + v * [0.2126, 0.7152, 0.0722][i]; }, 0);
  }
  function rgb(text) { return (text.match(/[\d.]+/g) || []).map(Number); }
  function behind(e) {
    for (; e; e = e.parentElement) { var c = rgb(getComputedStyle(e).backgroundColor); if (c.length === 3 || c[3] > 0) return c; }
    return [255, 255, 255];
  }

  if (document.documentElement.scrollWidth > wide) problems.push("the page is wider than the window");
  document.querySelectorAll("main *").forEach(function (e) {
    if (e.closest("svg")) return;
    var r = e.getBoundingClientRect();
    if (r.width && !e.closest(".table > *") && (r.right > wide + 1 || r.left < -1)) say(e.tagName + " sticks out", e);
    var own = [].some.call(e.childNodes, function (n) { return n.nodeType === 3 && n.data.trim(); });
    if (!own) return;
    var a = light(rgb(getComputedStyle(e).color)), b = light(behind(e));
    if ((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05) < 4.5) say(e.tagName + " is hard to read", e);
    if (parseFloat(getComputedStyle(e).fontSize) < 12) say(e.tagName + " is too small", e);
  });
  document.querySelectorAll("figure svg").forEach(function (svg) {
    var boxes = [].map.call(svg.querySelectorAll("rect"), function (r) { return r.getBBox(); });
    svg.querySelectorAll("text").forEach(function (t) {
      var b = t.getBBox(), x = b.x + b.width / 2, y = b.y + b.height / 2;
      var around = boxes.filter(function (r) { return x > r.x && x < r.x + r.width && y > r.y && y < r.y + r.height; })
        .sort(function (p, q) { return p.width * p.height - q.width * q.height; })[0] || svg.viewBox.baseVal;
      if (b.x < around.x || b.x + b.width > around.x + around.width || b.y < around.y || b.y + b.height > around.y + around.height) say("text leaves its box", t);
    });
  });
  document.querySelectorAll("a").forEach(function (a) {
    if (!a.hash || !document.getElementById(a.hash.slice(1))) say("dead link", a);
  });
  document.querySelectorAll("[src],[srcset],[poster],link,object,embed").forEach(function (e) { problems.push("loads " + e.outerHTML.slice(0, 90)); });
  parent.postMessage(JSON.stringify({ width: innerWidth, sections: document.querySelectorAll("section").length, problems: problems }), "*");
});
</script>
"""

HOST = """<!DOCTYPE html><meta charset="utf-8"><body style="margin:0">
<pre id="result">[]</pre>
<script>
addEventListener("message", function (e) {
  var out = document.getElementById("result"), all = JSON.parse(out.textContent);
  all.push(JSON.parse(e.data)); out.textContent = JSON.stringify(all);
});
</script>
%s"""


@unittest.skipUnless(EDGE, "Microsoft Edge required")
class TutorialPageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="muse_tutorial_test_")
        self.addCleanup(shutil.rmtree, self.tmp, True)
        with open(PAGE, encoding="utf-8") as fh:
            self.page = fh.read()

    def look(self, page):
        """Load one version of the page at every width in a fresh, offline, invisible browser."""
        with open(os.path.join(self.tmp, "page.html"), "w", encoding="utf-8") as fh:
            fh.write(page.replace("</body>", PROBE + "</body>"))
        frames = "".join('<iframe src="page.html" width="%d" height="900" style="border:0"></iframe>' % w for w in WIDTHS)
        host = os.path.join(self.tmp, "host.html")
        with open(host, "w", encoding="utf-8") as fh:
            fh.write(HOST % frames)
        res = subprocess.run(
            [EDGE, "--headless=new", "--disable-gpu", "--no-first-run", "--disable-extensions", "--disable-sync",
             "--disable-background-networking", "--disable-component-update", "--host-resolver-rules=MAP * ~NOTFOUND",
             "--user-data-dir=" + os.path.join(self.tmp, "profile"), "--window-size=1300,1000",
             "--virtual-time-budget=5000", "--dump-dom", "file:///" + host.replace("\\", "/")],
            capture_output=True, text=True, encoding="utf-8", errors="replace", creationflags=NO_WIN, timeout=60,
        )
        found = re.search(r'<pre id="result">(.*?)</pre>', res.stdout, re.S)
        self.assertIsNotNone(found, "Edge returned no page: %s %s" % (res.stdout[-300:], res.stderr[-600:]))
        reports = json.loads(html.unescape(found.group(1)))
        self.assertEqual(sorted(r["width"] for r in reports), sorted(WIDTHS), "a page did not finish loading")
        return reports

    def test_page_fits_reads_well_and_loads_nothing(self):
        self.assertNotRegex(self.page, r"url\(|@import|<script", "the page must stay one self-contained file")
        for report in self.look(self.page):
            self.assertGreaterEqual(report["sections"], 8)
            self.assertEqual(report["problems"], [], "at %d px" % report["width"])

    def test_the_check_notices_broken_pages(self):
        broken = self.page.replace("<footer>", '<footer><img src="missing.png" alt="">').replace(
            '<h2 id="faq">', '<p style="width:1400px;color:#ccc">Too wide and too pale</p><h2 id="questions">')
        for report in self.look(broken):
            text = "\n".join(report["problems"])
            for expected in ("wider than the window", "P sticks out", "P is hard to read", "dead link", "missing.png"):
                self.assertIn(expected, text, "at %d px" % report["width"])

    def test_names_match_the_real_programs(self):
        english = set()
        for table in (repo("installer", "UiStrings.cs"), repo("MuseBridge", "TrayStrings.cs")):
            with open(table, encoding="utf-8-sig") as fh:
                english |= set(re.findall(r'add\("\w+", "((?:[^"\\]|\\.)*)"', fh.read()))
        names = [html.unescape(n) for n in re.findall(r'class="ui">([^<]+)<', self.page)]
        self.assertGreater(len(names), 20)
        self.assertEqual(sorted(set(names) - english), [], "the tutorial names things that the programs do not show")


if __name__ == "__main__":
    unittest.main()
