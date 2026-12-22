"""Every text of the program that can be translated, and what the language tables still lack.
   python tools/texts.py            what's missing, left over, or has other {numbers} than the original
   python tools/texts.py list       every text with where it is"""
import glob, html, json, os, re, sys

sys.stdout.reconfigure(encoding="utf-8")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))) + os.sep
ARABIC = re.compile("[\u0600-\u06ff]")
ESC = {"n": "\n", "r": "\r", "t": "\t", '"': '"', "\\": "\\", "'": "'", "0": "\0"}


def code(s, i, holes):
    """The literal that starts at s[i] ('"' or '$"'): its text as Lang sees it (with {0}, {1:0.0}…) and where it ends."""
    inter = s[i] == "$"
    i += 2 if inter else 1
    out, n = [], 0
    while s[i] != '"':
        c = s[i]
        if c == "\\":
            if s[i + 1] == "u":
                out.append(chr(int(s[i + 2:i + 6], 16))); i += 6
            else:
                out.append(ESC[s[i + 1]]); i += 2
        elif inter and c in "{}" and s[i + 1] == c:
            out.append(c * 2); i += 2
        elif inter and c == "{":
            depth, j, form = 0, i + 1, ""
            while True:
                d = s[j]
                if d == '"' or s[j:j + 2] == '$"':
                    j = code(s, j, holes)[1]; continue
                if d == "'":
                    j += 4 if s[j + 1] == "\\" else 3; continue
                if d in "([{": depth += 1
                elif d == "}" and depth == 0: break
                elif d in ")]}": depth -= 1
                elif d == ":" and depth == 0 and s[j + 1] != ":" and s[j - 1] != ":":
                    e = s.index("}", j); form = s[j:e]; j = e; break
                j += 1
            out.append("{%d%s}" % (n, form)); n += 1; i = j + 1
        else:
            out.append(c); i += 1
    return "".join(out), i + 1


def texts():
    found = {}
    def add(t, where):
        if ARABIC.search(t): found.setdefault(t, []).append(where)
    for f in sorted(glob.glob(ROOT + "*.cs")):
        name = os.path.basename(f)
        if name == "Lang.cs" or name.endswith("Test.cs") and name not in ("SpeedTest.cs", "StressTest.cs"): continue
        s = open(f, encoding="utf-8-sig").read()
        for m in re.finditer(r'\b(?:Tr\((?=")|Tf\((?=\$"))', s):
            add(code(s, m.end(), None)[0], f"{name}:{s.count(chr(10), 0, m.start()) + 1}")

        for m in re.finditer(r"//.*?\btexts: (.*)", s):  # names that are kept as they were written and shown through Tr
            for x in m[1].split(" | "): add(x.strip(), f"{name}:{s.count(chr(10), 0, m.start()) + 1}")
        if name == "PhoneServer.cs":
            for m in re.finditer(r"\[\[(.+?)\]\]", s): add(m[1], f"{name}:{s.count(chr(10), 0, m.start()) + 1}")
    s = open(ROOT + "ControlPanel.xaml", encoding="utf-8-sig").read()
    for m in re.finditer(r"\{g:Tr '((?:[^'\\]|\\.)*)'\}", s):
        add(re.sub(r"\\(.)", r"\1", html.unescape(m[1])), f"ControlPanel.xaml:{s.count(chr(10), 0, m.start()) + 1}")
    return found


if __name__ == "__main__":
    all_ = texts()
    if sys.argv[1:] == ["list"]:
        for t, w in all_.items(): print(json.dumps(t, ensure_ascii=False), " ".join(w[:3]))
        sys.exit()
    bad = 0
    for l in ("fus", "en"):
        have = json.load(open(ROOT + f"Languages/{l}.json", encoding="utf-8"))
        holes = lambda t: sorted(re.findall(r"(?<!\{)\{(\d+)[^}]*\}", t))
        miss = [t for t in all_ if t not in have]; old = [t for t in have if t not in all_]
        odd = [t for t in all_ if t in have and set(holes(t)) != set(holes(have[t]))]
        left = [t for t in have if l == "en" and ARABIC.search(have[t])]
        bad += len(miss) + len(odd) + len(left)
        print(f"{l}: {len(have)} of {len(all_)}; missing {len(miss)}, no longer used {len(old)}, other numbers {len(odd)}, still Arabic {len(left)}")
        for k, x in (("missing", miss), ("other numbers", odd), ("still Arabic", left), ("not used", old)):
            for t in x[:40]: print("  ", k, json.dumps(t, ensure_ascii=False), " ".join(all_.get(t, [])[:2]))
    sys.exit(bool(bad))
