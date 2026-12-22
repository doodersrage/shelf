import { test, expect } from "@playwright/test";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { createBook, ready, signUp, unique, upload } from "../helpers.mjs";

const axe = readFileSync(createRequire(import.meta.url).resolve("axe-core/axe.min.js"), "utf8");

// What axe finds wrong with the page as it is now, each named with where it was found.
async function audit(page, where) {
  await page.addScriptTag({ content: axe });
  const violations = await page.evaluate(async () =>
    (await window.axe.run(document, { runOnly: ["wcag2a", "wcag2aa", "wcag21aa", "best-practice"] })).violations
      .map((violation) => `${violation.id}: ${violation.nodes.map((node) => node.target.join(" ")).join(", ")}`));
  return violations.map((violation) => `${where} ${violation}`);
}

test("every page passes an accessibility audit in both themes", async ({ browser }) => {
  // Every page twice, in both themes: longer than one test is given, and longer in Firefox.
  test.slow();
  const page = await signUp(browser, unique("Auditor"));
  const book = await createBook(page, { title: "Moby-Dick", author: "Herman Melville", status: "Reading", pages: 600, currentPage: 120, tags: ["sea"] });
  await upload(page, book.id, "ebook", "moby.epub", "application/epub+zip");
  await upload(page, book.id, "audio", "chapters.m4b", "audio/mp4");
  await page.request.post(`/books/${book.id}/quotes`, { data: { text: "Call me Ishmael.", page: 1 } });
  const year = new Date().getFullYear();
  const walden = await createBook(page, { title: "Walden", author: "Henry David Thoreau", status: "Finished", pages: 352, rating: 5, loved: true, finishedOn: `${year}-01-15`, tags: ["nature"] });
  const club = await (await page.request.post("/books/clubs", { data: { name: "Sea readers" } })).json();
  await page.request.post(`/books/clubs/${club.id}/books`, { data: { bookId: book.id } });
  const collection = await (await page.request.post("/books/collections", { data: { name: "Sea stories", description: "Books about the sea." } })).json();
  await page.request.post(`/books/collections/${collection.id}/books`, { data: { bookId: book.id } });
  await page.request.put(`/books/collections/${collection.id}/books/${book.id}`, { data: { note: "Start with the whale." } });
  await page.request.put(`/books/collections/${collection.id}/plan`, { data: { readBy: `${year + 1}-01-01` } });
  await page.request.post(`/books/${book.id}/links`, { data: { toBookId: walden.id, kind: "Contrasts", note: "Sea and pond." } });
  await page.request.post("/books/goals", { data: { kind: "Tag", name: "nature", target: 3 } });
  await page.request.post("/books/journal", { data: { text: "Read the first chapters on the ferry.", bookId: book.id } });
  const clubBook = (await (await page.request.get(`/books/clubs/${club.id}`)).json()).books[0];
  await page.request.post(`/books/clubs/${club.id}/meetings`, { data: { clubBookId: clubBook.id, at: new Date(Date.now() + 7 * 86400000).toISOString(), through: "Chapters 1–20", agenda: "Ishmael and Queequeg." } });
  await page.request.post(`/books/clubs/${club.id}/books/${clubBook.id}/posts`, { data: { text: "The whale wins.", spoiler: true } });
  const paper = await createBook(page, { title: "Two Years Before the Mast", author: "Richard Henry Dana", status: "Want", location: "Study", loanedTo: "Ishmael" });
  const kept = await (await page.request.post(`/books/${paper.id}/quotes`, { data: { text: "The sea, the sea." } })).json();
  await page.request.delete(`/books/${paper.id}/quotes/${kept.id}`);
  await page.request.post("/books/scans", { data: { kind: "Check", location: "Study" } });
  const topic = await (await page.request.post("/books/research", { data: { question: "Why do sailors tell stories?" } })).json();
  await page.request.post(`/books/research/${topic.id}/notes`, { data: { bookId: book.id, place: "ch. 1", text: "Ishmael frames it all." } });
  await page.request.post("/books/words", { data: { word: "baleine", language: "French", meaning: "whale" } });
  const room = await (await page.request.post("/books/storage", { data: { name: "Study room", kind: "Room" } })).json();
  await page.request.post("/books/storage", { data: { name: "", kind: "Box", destinationId: room.id } });
  await page.request.post("/books/rules", { data: { name: "Finished sea books", trigger: "Finished", conditions: { tag: "sea" }, actions: [{ kind: "AddToCollection", value: "Sea stories" }] } });
  await page.request.post(`/books/queue/${book.id}`);
  await page.request.post("/books/legacy/recipients", { data: { name: "A niece", rest: true } });

  const pages = ["/", "/library", "/reading", "/insights", "/library?view=list", "/library?add=1", `/library/${book.id}`, `/library/${book.id}/read`, `/library/${book.id}/listen`, "/quotes", "/search?q=ishmael",
    "/free", "/import/audiobookshelf", "/import/calibre", "/authors", "/series", "/places", "/copies", "/recommenders", "/years", `/years/${year}`, "/loans", "/shelves", "/collections", `/collections/${collection.id}`, "/duplicates", "/clubs", `/clubs/${club.id}`, "/stats", "/backup", "/sync", "/account", "/admin", "/next", "/podcasts", "/downloads", "/wanted", "/find", "/find?q=Harbour", "/tidy", "/activity", "/journal", "/map", `/map?book=${book.id}`, "/scan", "/add", "/trash", "/labels?place=Study", `/c/${paper.id}`, "/agenda", "/dna", "/research", `/research/${topic.id}`, "/words", "/import/spreadsheet",
    "/places/labels", `/places/${room.id}`, "/moving", "/queue", "/rules", "/lifecycle", "/ask", "/ask?q=sea%20stories", "/account/legacy", "/admin/health", "/admin/access", "/admin?tab=tab-backups", "/admin?tab=tab-system", "/admin?tab=tab-activity", "/help", "/search?q=ferry&in=mine"];
  const failures = [];
  for (const scheme of ["light", "dark"]) {
    await page.emulateMedia({ colorScheme: scheme });
    for (const url of pages) {
      await page.goto(url, { waitUntil: "networkidle" });
      failures.push(...(await audit(page, `${scheme} ${url}`)));
    }
  }

  // Behind a proxy Shelf doesn't trust, an admin is told on the admin page and on Server health. Only the first reader
  // on the shelf is an admin: this one, in the first browser to run.
  if ((await (await page.request.get("/admin/health")).text()).includes("Nightly backups")) {
    await page.setExtraHTTPHeaders({ "X-Forwarded-Proto": "https" });
    for (const scheme of ["light", "dark"]) {
      await page.emulateMedia({ colorScheme: scheme });
      await page.goto("/admin", { waitUntil: "networkidle" });
      await expect(page.getByText("Shelf is ignoring your proxy")).toBeVisible();
      failures.push(...(await audit(page, `${scheme} /admin with its proxy ignored`)));
      await page.getByRole("link", { name: "See how to fix it" }).click();
      await expect(page.getByText("This visit reached Shelf from")).toBeVisible();
      failures.push(...(await audit(page, `${scheme} /admin/health with its proxy ignored`)));
      await page.screenshot({ path: test.info().outputPath(`proxy-${scheme}.png`) });
    }
    await page.setExtraHTTPHeaders({});
  }

  expect(failures, failures.join("\n")).toEqual([]);
});

// The pages someone signed out sees (signing in and up, a forgotten password, a list shared by link, an address with
// nothing at it), and what opens over a page (Go to, the keyboard shortcuts), pass the same audit in both themes.
test("signed-out pages, shared lists, and what opens over a page pass an accessibility audit", async ({ browser }) => {
  test.slow();
  const page = await signUp(browser, unique("Sharer"));
  const book = await createBook(page, { title: "Kidnapped", author: "Robert Louis Stevenson" });
  const collection = await (await page.request.post("/books/collections", { data: { name: "Adventures", description: "Books to read aloud." } })).json();
  await page.request.post(`/books/collections/${collection.id}/books`, { data: { bookId: book.id } });
  await page.goto(`/collections/${collection.id}`);
  await ready(page);
  await page.getByRole("button", { name: "Share by link" }).click();
  const shared = new URL(await page.locator("#share-link input").inputValue()).pathname;

  const stranger = await (await browser.newContext()).newPage();
  const failures = [];
  for (const scheme of ["light", "dark"]) {
    await stranger.emulateMedia({ colorScheme: scheme });
    for (const url of ["/signin", "/signup", "/forgot", "/reset", shared, "/shared/not-a-real-link", "/nowhere-at-all"]) {
      await stranger.goto(url, { waitUntil: "networkidle" });
      failures.push(...(await audit(stranger, `${scheme} signed out ${url}`)));
    }

    // Opened over a page: Go to, and the keyboard shortcuts.
    await page.emulateMedia({ colorScheme: scheme });
    await page.goto("/library", { waitUntil: "networkidle" });
    await ready(page);
    await page.keyboard.press("Control+k");
    const box = page.getByRole("combobox", { name: "Go to a page or a book" });
    await expect(box).toBeFocused();
    await box.fill("kid");
    await expect(page.locator("#jump-list").getByRole("option").first()).toBeVisible();
    failures.push(...(await audit(page, `${scheme} Go to`)));
    await page.keyboard.press("Escape");
    // From a page fresh, as "?" typed into a box would be only a question mark.
    await page.goto("/library", { waitUntil: "networkidle" });
    await ready(page);
    await page.keyboard.press("?");
    await expect(page.getByRole("dialog", { name: "Keyboard shortcuts" })).toBeVisible();
    failures.push(...(await audit(page, `${scheme} keyboard shortcuts`)));
    await page.keyboard.press("Escape");
  }

  expect(failures, failures.join("\n")).toEqual([]);
});

// What a reader opens while reading and listening, at a phone's width: the contents, the text settings, the mini
// player on another page, and the bar for changing many books at once.
test("the reader's panels, the mini player, and the bulk bar pass an accessibility audit on a phone", async ({ browser }) => {
  test.slow();
  const page = await signUp(browser, unique("Panel Auditor"), { viewport: { width: 390, height: 844 } });
  const book = await createBook(page, { title: "The Harbour", author: "Someone", status: "Reading" });
  await upload(page, book.id, "ebook", "koreader.epub", "application/epub+zip");
  await upload(page, book.id, "audio", "chapters.m4b", "audio/mp4");
  await createBook(page, { title: "A Second Book", author: "Someone Else", status: "Want" });

  const failures = [];
  for (const scheme of ["light", "dark"]) {
    await page.emulateMedia({ colorScheme: scheme });
    await page.goto(`/library/${book.id}/read`, { waitUntil: "networkidle" });
    await ready(page);
    await expect(page.locator(".reader-where")).toContainText("Chapter", { timeout: 20_000 });
    await page.getByRole("button", { name: "Contents" }).click();
    await expect(page.getByRole("navigation", { name: "Contents" })).toBeVisible();
    failures.push(...(await audit(page, `${scheme} reader contents`)));
    await page.keyboard.press("Escape");
    await page.getByRole("button", { name: "Text settings" }).click();
    await expect(page.getByRole("dialog", { name: "Text settings" })).toBeVisible();
    failures.push(...(await audit(page, `${scheme} reader text settings`)));
    await page.keyboard.press("Escape");

    // Playing, then moved on: the mini player over the library.
    await page.goto(`/library/${book.id}/listen`, { waitUntil: "networkidle" });
    await ready(page);
    await page.locator(".listen [data-player=toggle]").click();
    await page.getByRole("link", { name: "Library", exact: true }).first().click();
    await page.waitForURL((url) => url.pathname === "/library");
    await ready(page);
    await expect(page.locator("#mini-player")).toBeVisible();
    failures.push(...(await audit(page, `${scheme} mini player`)));
    await page.locator("#mini-player").getByRole("button", { name: "Close the player" }).click();

    // Two books chosen in the list: the bar for changing them together.
    await page.goto("/library?view=list", { waitUntil: "networkidle" });
    await ready(page);
    await page.check('input[aria-label="Choose The Harbour"]');
    await page.check('input[aria-label="Choose A Second Book"]');
    await expect(page.locator(".bulk-bar")).toBeVisible();
    failures.push(...(await audit(page, `${scheme} bulk bar`)));
  }

  expect(failures, failures.join("\n")).toEqual([]);
});

// The pages most used, in each language Shelf speaks: longer words must not break them, and labels stay labels.
test("the main pages pass an accessibility audit in Spanish, French, and German", async ({ browser }) => {
  test.slow();
  const failures = [];
  for (const locale of ["es-ES", "fr-FR", "de-DE"]) {
    const page = await signUp(browser, unique(`Auditor ${locale}`), { locale });
    const book = await createBook(page, { title: "Moby-Dick", author: "Herman Melville", status: "Reading" });
    for (const url of ["/", "/library", `/library/${book.id}`, "/account", "/stats", "/backup"]) {
      await page.goto(url, { waitUntil: "networkidle" });
      // Drawn in that language, or the audit says nothing of it.
      await expect(page.locator("html")).toHaveAttribute("lang", locale.slice(0, 2));
      failures.push(...(await audit(page, `${locale} ${url}`)));
    }

    const stranger = await (await browser.newContext({ locale })).newPage();
    for (const url of ["/signin", "/signup"]) {
      await stranger.goto(url, { waitUntil: "networkidle" });
      failures.push(...(await audit(stranger, `${locale} signed out ${url}`)));
    }
  }

  expect(failures, failures.join("\n")).toEqual([]);
});

// Home with something shared: a book lent to the reader and another reader's open shelf, drawn and audited.
test("a few old highlights come round on Home, are chosen for one at a time, and pass an accessibility audit", async ({ browser }) => {
  const page = await signUp(browser, unique("Rememberer"), { viewport: { width: 390, height: 844 } });
  // Ten kept on a Kindle last year, in two books.
  const books = ["The First Tide", "The Second Tide"];
  for (const title of books) await createBook(page, { title, author: "Some Writer", status: "Finished" });
  const clippings = Array.from({ length: 10 }, (_, n) => `${books[n % 2]} (Writer, Some)\r\n- Your Highlight on page ${n + 1} | Location ${n + 1}0-${n + 1}2 | Added on Sunday, 5 October 2025 09:1${n}:00\r\n\r\nPassage number ${n}.\r\n==========\r\n`).join("");
  const sent = await page.request.post("/books/highlights/kindle", { multipart: { file: { name: "My Clippings.txt", mimeType: "text/plain", buffer: Buffer.from(clippings) } } });
  expect(sent.ok()).toBe(true);

  const section = page.locator("#passages");
  const failures = [];
  for (const scheme of ["light", "dark"]) {
    await page.emulateMedia({ colorScheme: scheme });
    await page.goto("/", { waitUntil: "networkidle" });
    await expect(section.locator("blockquote")).toHaveCount(3);
    // With the pointer over a quiet button that sends a form, which must stay readable.
    await section.getByRole("button", { name: "Keep it coming" }).first().hover();
    failures.push(...(await audit(page, `${scheme} Home highlights`)));
  }

  const [first, ...rest] = await section.locator("blockquote").allTextContents();
  await section.getByRole("button", { name: "Keep it coming" }).first().click();
  await expect(section.getByRole("status")).toHaveText("It will come round again in a month.");
  await expect(section.locator("blockquote")).toHaveText(rest);
  await expect(section).not.toContainText(first.trim());
  await section.getByRole("button", { name: "Don't show it again" }).first().click();
  await expect(section.locator("blockquote")).toHaveCount(1);
  await section.getByRole("button", { name: "Less often" }).click();
  await expect(section).toContainText("That's all for today.");
  await page.screenshot({ path: test.info().outputPath("passages.png") });

  await page.goto("/quotes");
  await ready(page);
  await page.getByRole("button", { name: "Let them come round again" }).click();
  await expect(page.getByText("Kept off Home")).toHaveCount(0);
  expect(failures, failures.join("\n")).toEqual([]);
});

test("Home's Shared with you passes an accessibility audit", async ({ browser }) => {
  const readerName = unique("Shared Home Reader");
  const page = await signUp(browser, readerName);
  const lender = await signUp(browser, unique("Shared Home Lender"));
  const lent = await createBook(lender, { title: "Lent Over", author: "Someone", status: "Finished" });
  await upload(lender, lent.id, "ebook", "koreader.epub", "application/epub+zip");
  // Named apart: the shelves other runs opened on this server show here too, as they should.
  const openTitle = unique("On The Open Shelf");
  await createBook(lender, { title: openTitle, author: "Someone Else", status: "Want" });
  await lender.request.put("/books/shelves/open", { data: { open: true } });
  const readers = await (await lender.request.get("/readers")).json();
  const readerId = readers.find((reader) => reader.name === readerName).id;
  await lender.request.post(`/books/${lent.id}/lend`, { data: { readerId } });

  const failures = [];
  for (const scheme of ["light", "dark"]) {
    await page.emulateMedia({ colorScheme: scheme });
    await page.goto("/", { waitUntil: "networkidle" });
    await expect(page.getByRole("heading", { name: "Shared with you" })).toBeVisible();
    await expect(page.getByRole("link", { name: "Read" }).first()).toBeVisible();
    await expect(page.getByRole("link", { name: new RegExp(openTitle) })).toBeVisible();
    failures.push(...(await audit(page, `${scheme} Home shared`)));
  }

  await page.emulateMedia({ colorScheme: "light" });
  await page.locator(".shared-with-you").screenshot({ path: test.info().outputPath("shared-with-you.png") });
  expect(failures, failures.join("\n")).toEqual([]);
});
