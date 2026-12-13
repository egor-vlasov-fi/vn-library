#!/usr/bin/env python3
"""Scan a source tree (or a git repository's whole history) for things that must not be published: credentials, connection codes,
personal paths and identifiers, private profiles and logs. Prints where and what KIND of thing was found, never the value itself.

  python scan_secrets.py tree <dir>          files under <dir>
  python scan_secrets.py history <repo>      every version of every file in every commit of the repository (git log -p --all)
Exit code 1 when something was found. Lines with "scan-secrets: test-fixture" are reported as fixtures, not findings."""
import os, re, subprocess, sys

PATTERNS = [
    ("telegram-bot-token", re.compile(r"\b\d{8,10}:[A-Za-z0-9_-]{35}\b")),
    ("github-token", re.compile(r"\b(gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,})\b")),
    ("vn-inbox-connection-code", re.compile(r"vnlinbox1:[A-Za-z0-9_-]{40,}")),
    ("pairing-bundle", re.compile(r"vnlpair1:[A-Za-z0-9_-]{30,}")),
    ("railway-token", re.compile(r"RAILWAY_(API_)?TOKEN\s*[=:]\s*\S{8,}", re.I)),
    ("api-token-assignment", re.compile(r"(VNL_API_TOKEN|api_token|IGDB_CLIENT_SECRET|client_secret|steamgriddb[_-]?key|alphacoders[_-]?key|steam[_-]?web[_-]?key)\s*[\"']?\s*[=:]\s*[\"']?[A-Za-z0-9_\-]{20,}", re.I)),
    ("private-key", re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----")),
    ("telegram-user-id", re.compile(r"(TELEGRAM_ALLOWED_USER_ID|allowed_user_id)\s*[\"']?\s*[=:]\s*[\"']?\d{6,}", re.I)),
    ("personal-email", re.compile(r"\b[A-Za-z0-9._%+-]+@(gmail|outlook|hotmail|yahoo|icloud|proton(mail)?)\.[a-z.]+\b", re.I)),
    ("user-profile-path", re.compile(r"[Cc]:[\\/]+Users[\\/]+(?!Public\b|USERNAME\b|you\b|<)[A-Za-z0-9._-]+")),
    ("railway-domain", re.compile(r"\b[a-z0-9-]+\.up\.railway\.app\b", re.I)),
]
RISKY_NAMES = re.compile(r"(^|/)(\.env(\..*)?|.*\.key|phone-inbox\.(json|key)|steam-owned\.json|.*\.sqlite3(-wal|-shm)?|library\.json(\.bak)?|settings\.json(\.bak)?|"
                         r"preview-data\.json|wallpaper-sets\.json|my-artwork\.json|games\.json|vnlibrary\.log|.*\.lnk|config\.json)$", re.I)
SKIP_DIRS = {".git", "bin", "obj", "__pycache__", "node_modules", ".vs"}
BINARY = {".png", ".jpg", ".jpeg", ".ico", ".dll", ".exe", ".zip", ".pdb", ".gif", ".webp", ".ttf", ".otf", ".woff", ".woff2"}
FIXTURE = "scan-secrets: test-fixture"
TEST_VALUES = re.compile(r"TEST|test|fake|dev-api|example|0123456789|abcdef|launcher-api-token|owner-launcher|paired-token", re.I)


def scan_text(name, text, out):
    for n, line in enumerate(text.splitlines(), 1):
        for kind, rx in PATTERNS:
            m = rx.search(line)
            if not m:
                continue
            fixture = FIXTURE in line or bool(TEST_VALUES.search(m.group(0)))
            out.append((name, n, kind, fixture))


def tree(root):
    out, risky = [], []
    for d, dirs, files in os.walk(root):
        dirs[:] = [x for x in dirs if x not in SKIP_DIRS]
        for f in files:
            p = os.path.join(d, f)
            rel = os.path.relpath(p, root).replace("\\", "/")
            if RISKY_NAMES.search(rel):
                risky.append(rel)
            if os.path.splitext(f)[1].lower() in BINARY or os.path.getsize(p) > 5_000_000:
                continue
            try:
                scan_text(rel, open(p, encoding="utf-8", errors="replace").read(), out)
            except OSError:
                pass
    return out, risky


def history(repo):
    out, risky = [], []
    names = subprocess.run(["git", "-C", repo, "log", "--all", "--name-only", "--pretty=format:"], capture_output=True, text=True, encoding="utf-8", errors="replace").stdout
    risky = sorted({n for n in names.splitlines() if n and RISKY_NAMES.search(n)})
    log = subprocess.run(["git", "-C", repo, "log", "--all", "-p", "--no-color", "--pretty=format:@@commit %h"], capture_output=True, text=True, encoding="utf-8", errors="replace").stdout
    commit, path = "?", "?"
    for line in log.splitlines():
        if line.startswith("@@commit "):
            commit = line.split()[1]
        elif line.startswith("+++ b/"):
            path = line[6:]
        elif line.startswith("+") and not line.startswith("+++"):
            tmp = []
            scan_text(f"{commit}:{path}", line[1:], tmp)
            out.extend(tmp)
    return out, risky


def main(argv):
    mode, target = argv[0], argv[1]
    found, risky = tree(target) if mode == "tree" else history(target)
    real = [f for f in found if not f[3]]
    fixtures = [f for f in found if f[3]]
    seen = set()
    print(f"scan {mode} {target}")
    for name, n, kind, _ in real:
        key = (name.split(":")[-1], kind) if mode == "history" else (name, n, kind)
        if key in seen:
            continue
        seen.add(key)
        print(f"  FINDING {kind:26} {name}:{n}")
    print(f"  {len(real)} finding(s) in {len(seen)} place(s); {len(fixtures)} test fixture value(s) ignored")
    for r in risky:
        print(f"  RISKY FILE NAME {r}")
    return 1 if real or risky else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
