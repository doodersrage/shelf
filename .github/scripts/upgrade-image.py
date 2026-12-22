#!/usr/bin/env python3
"""Upgrades a shelf made by an older published image to a newly built one, and checks that nothing is lost.

An older release is started on an empty volume, a reader signs up over HTTP and keeps books, an e-book, a highlight,
a quote, and a reading session; then the new image starts on the same volume, and everything is read back.

Usage: upgrade-image.py <new image> <old version>[:postgres] [...]
Such as: upgrade-image.py shelf:ci 1.0.0 1.9.0:postgres
"""
import hashlib
import http.cookiejar
import io
import json
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
import zipfile

REPOSITORY = "ghcr.io/doodersrage/shelf"
NAME, PASSWORD = "Long Time Reader", "a long enough password"


def docker(*arguments, check=True):
    done = subprocess.run(["docker", *arguments], capture_output=True, text=True)
    if check and done.returncode:
        raise RuntimeError(f"docker {' '.join(arguments[:3])}: {done.stderr.strip()}")
    return done.stdout.strip()


def epub():
    file = io.BytesIO()
    with zipfile.ZipFile(file, "w") as book:
        book.writestr("mimetype", "application/epub+zip")
        book.writestr("META-INF/container.xml", '<container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="c.opf" media-type="application/oebps-package+xml"/></rootfiles></container>')
        book.writestr("c.opf", '<package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="i"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="i">old</dc:identifier><dc:title>Kept Through</dc:title><dc:language>en</dc:language></metadata><manifest><item id="a" href="a.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="a"/></spine></package>')
        book.writestr("a.xhtml", '<html xmlns="http://www.w3.org/1999/xhtml"><head><title>One</title></head><body><p>A passage worth keeping through every version.</p></body></html>')
    return file.getvalue()


class Shelf:
    """A running container, and a browser's worth of cookies for it."""

    def __init__(self, name, image, options):
        self.name = name
        docker("run", "-d", "--name", name, "-p", "127.0.0.1::8080", *options, image)
        self.url = "http://" + docker("port", name, "8080").splitlines()[0]
        self.web = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        for _ in range(120):
            try:
                self.web.open(self.url + "/signin", timeout=3).read()
                return
            except (OSError, urllib.error.URLError):
                if docker("inspect", "-f", "{{.State.Running}}", name) != "true":
                    break
                time.sleep(1)
        raise RuntimeError(f"{image} did not start:\n" + self.logs()[-3000:])

    def logs(self):
        done = subprocess.run(["docker", "logs", self.name], capture_output=True, text=True)
        return done.stdout + done.stderr

    def get(self, path):
        return self.web.open(self.url + path, timeout=30).read()

    def json(self, path):
        return json.loads(self.get(path))

    def post(self, path, value):
        request = urllib.request.Request(self.url + path, json.dumps(value).encode(), {"Content-Type": "application/json"})
        answer = self.web.open(request, timeout=30).read()
        return json.loads(answer) if answer else None

    def upload(self, path, name, content):
        edge = uuid.uuid4().hex
        body = f'--{edge}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\nContent-Type: application/epub+zip\r\n\r\n'.encode() + content + f"\r\n--{edge}--\r\n".encode()
        self.web.open(urllib.request.Request(self.url + path, body, {"Content-Type": f"multipart/form-data; boundary={edge}"}), timeout=30).read()

    def form(self, page, values):
        """Fills in the page's form as a browser would, its hidden fields included."""
        html = self.get(page).decode()
        form = next(found for found in re.findall(r"<form.*?</form>", html, re.S) if 'name="password"' in found)
        fields = {}
        for tag in re.findall(r"<input[^>]*>", form):
            attributes = dict(re.findall(r'([\w-]+)="([^"]*)"', tag))
            if "name" in attributes:
                fields[attributes["name"]] = values.get(attributes["name"], attributes.get("value", ""))
        action = re.search(r'action="([^"]*)"', form).group(1).replace("&amp;", "&")
        answer = self.web.open(urllib.parse.urljoin(self.url + page, action), urllib.parse.urlencode(fields).encode(), timeout=30)
        if "/sign" in answer.url:
            raise RuntimeError(f"{page} was turned down: {answer.url}")

    def stop(self):
        docker("stop", self.name)


def kept(shelf):
    """What the reader has, as every version since the first tells it."""
    books = sorted(shelf.json("/books"), key=lambda book: book["id"])
    fields = ("id", "title", "author", "status", "tags", "rating", "finishedOn", "currentPage")
    found = {"books": [{field: book.get(field) for field in fields} for book in books]}
    for book in found["books"]:
        found[f"highlights {book['id']}"] = [(mark["text"], mark.get("note")) for mark in shelf.json(f"/books/{book['id']}/highlights")]
        found[f"quotes {book['id']}"] = [(quote["text"], quote.get("page")) for quote in shelf.json(f"/books/{book['id']}/quotes")]
        found[f"sessions {book['id']}"] = [(session["date"], session["fromPage"], session["toPage"], session["note"]) for session in shelf.json(f"/books/{book['id']}")["sessions"]]
    return found


def upgrade(new, version, postgres):
    label = f"{version} on {'PostgreSQL' if postgres else 'SQLite'}"
    run = f"shelf-upgrade-{uuid.uuid4().hex[:8]}"
    names, volume = [f"{run}-old", f"{run}-new", f"{run}-again"], f"{run}-data"
    options = ["-v", f"{volume}:/data"]
    try:
        docker("volume", "create", volume)
        if postgres:
            docker("network", "create", run)
            names.append(f"{run}-db")
            docker("run", "-d", "--name", names[-1], "--network", run, "-e", "POSTGRES_USER=shelf", "-e", "POSTGRES_PASSWORD=shelf", "postgres:17")
            # Twice in a row: the first start sets the database up and restarts it.
            for _ in range(60):
                if subprocess.run(["docker", "exec", names[-1], "psql", "-h", "127.0.0.1", "-U", "shelf", "-c", "select 1"], capture_output=True, env=None).returncode == 0:
                    break
                time.sleep(1)
            options += ["--network", run, "-e", "Database__Provider=Postgres", "-e", f"ConnectionStrings__Postgres=Host={names[-1]};Database=shelf;Username=shelf;Password=shelf"]

        old = Shelf(names[0], f"{REPOSITORY}:{version}", options)
        old.form("/signup", {"name": NAME, "email": "reader@example.test", "password": PASSWORD, "confirm": PASSWORD})
        file = epub()
        reading = old.post("/books", {"title": "Kept Through", "author": "Someone Älter", "status": "Reading", "tags": ["old", "ünïcode"]})
        old.post("/books", {"title": "Finished Long Ago", "author": "Another", "status": "Finished", "tags": []})
        old.upload(f"/books/{reading['id']}/ebook", "kept.epub", file)
        old.post(f"/books/{reading['id']}/highlights", {"chapterIndex": 0, "text": "worth keeping", "note": "Yes.", "prefix": "A passage ", "suffix": " through"})
        old.post(f"/books/{reading['id']}/quotes", {"text": "Every version.", "page": 3})
        old.post(f"/books/{reading['id']}/sessions", {"date": "2026-01-02", "fromPage": 1, "toPage": 12, "note": "Begun."})
        before = kept(old)
        assert len(before["books"]) == 2 and before[f"highlights {reading['id']}"] and before[f"quotes {reading['id']}"] and before[f"sessions {reading['id']}"], before
        old.stop()

        # Twice: the second start finds the database already up to date.
        changed = False
        for name in names[1:3]:
            shelf = Shelf(name, new, options)
            changed = changed or "Applying migration" in shelf.logs()
            shelf.get("/health")
            shelf.form("/signin", {"name": NAME, "email": NAME, "password": PASSWORD})
            after = kept(shelf)
            assert after == before, f"{label}: changed by the upgrade\nbefore {before}\nafter  {after}"
            assert hashlib.sha256(shelf.get(f"/books/{reading['id']}/ebook/file")).digest() == hashlib.sha256(file).digest(), "the e-book differs"
            for page in ("/", "/library", f"/library/{reading['id']}", f"/library/{reading['id']}/read", "/stats", "/journal"):
                shelf.get(page)
            shelf.post("/books", {"title": "Added After", "author": "New", "status": "Want", "tags": []})
            shelf.json("/books")
            before = kept(shelf)
            backups = docker("exec", name, "sh", "-c", "find /data -name '*-before-upgrade.zip' | wc -l")
            shelf.stop()
        # A version whose database is the same needs no backup. On PostgreSQL the backup holds the database only with
        # pg_dump, which the image leaves out; the documentation says the update goes on without.
        wanted = "1" if changed else "0"
        assert postgres or backups == wanted, f"{label}: {backups} backups taken before the upgrade, where {wanted} was expected"
        print(f"ok    {label}: books, e-book, highlight, quote, and session kept; backups before upgrading: {backups}")
        return True
    except Exception as problem:  # noqa: BLE001 - every kind of failure is told, and the next version still tried.
        print(f"FAIL  {label}: {type(problem).__name__}: {problem}")
        return False
    finally:
        docker("rm", "-f", "-v", *names, check=False)
        docker("volume", "rm", volume, check=False)
        if postgres:
            docker("network", "rm", run, check=False)


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    results = [upgrade(sys.argv[1], *(lambda parts: (parts[0], parts[1:] == ["postgres"]))(item.split(":"))) for item in sys.argv[2:]]
    sys.exit(0 if all(results) else 1)
