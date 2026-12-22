import { test, expect } from "@playwright/test";
import { createBook, emailOf, fixture, noProblems, PASSWORD, ready, signUp, unique, upload } from "../helpers.mjs";

const bookFrame = (page) => page.frameLocator(".shelf-epub iframe").first();

// One book from the file it came in as to its second reading, each step where the last one left it.
test("a book is added, read, listened to, highlighted, finished, and read again, as one book throughout", async ({ browser }) => {
  test.slow();
  const page = await signUp(browser, unique("Wayfarer"));
  await page.goto("/library?add=1");
  await ready(page);
  await page.locator('form[action="/books/import/files"] input[name=file]').setInputFiles([fixture("moby.epub")]);
  await Promise.all([page.waitForURL(/imported=/), page.locator('form[action="/books/import/files"] button[type=submit]').click()]);
  // The first reader on a new shelf has a sample book as well.
  const ours = async () => (await (await page.request.get("/books")).json()).filter((book) => book.title === "Moby-Dick");
  const [book] = await ours();
  expect(Date.now() - Date.parse(book.addedAt)).toBeLessThan(10 * 60_000);
  await upload(page, book.id, "audio", "chapters.m4b", "audio/mp4");
  const place = async () => (await (await page.request.get(`/books/${book.id}/place`)).json());
  const kept = async () => (await (await page.request.get(`/books/${book.id}`)).json());

  // Opened, and read on to the second chapter.
  await page.goto(`/library/${book.id}`);
  await ready(page);
  await page.getByRole("button", { name: "Start reading" }).click();
  await expect.poll(async () => (await kept()).status).toBe("Reading");
  await page.goto(`/library/${book.id}/read`);
  await ready(page);
  const where = page.locator(".reader-where");
  await expect(where).toContainText("Chapter 1 of 2", { timeout: 20_000 });
  await page.getByRole("button", { name: "Contents" }).click();
  await page.locator(".epub-toc button").nth(1).click();
  await expect(where).toContainText("Chapter 2 of 2");
  await expect.poll(async () => (await place()).ebookChapter).toBe(1);

  // Left and opened again, from Home: the same chapter. Then on in the recording, not at its start.
  await page.goto("/");
  await ready(page);
  await expect(page.locator(".continue-title")).toHaveText(book.title);
  await page.goto(`/library/${book.id}/read`);
  await ready(page);
  await expect(where).toContainText("Chapter 2 of 2", { timeout: 20_000 });

  // A passage kept with a note.
  await bookFrame(page).locator("p").first().evaluate((paragraph) => {
    const range = document.createRange();
    range.selectNodeContents(paragraph);
    getSelection().removeAllRanges();
    getSelection().addRange(range);
    document.dispatchEvent(new MouseEvent("mouseup", { bubbles: true }));
  });
  await page.fill(".reader textarea", "Kept on the way.");
  await page.click('button:text-is("Highlight")');
  await expect.poll(async () => (await (await page.request.get(`/books/${book.id}/highlights`)).json()).map((mark) => mark.note)).toEqual(["Kept on the way."]);

  await page.getByRole("button", { name: "More" }).click();
  await Promise.all([page.waitForURL(/\/listen\?/), page.click('button:text-is("Continue in the audiobook")')]);
  await ready(page);
  await expect.poll(async () => (await page.evaluate(() => window.shelfPlayer.now())).seconds).toBeGreaterThan(1);

  // Finished, then begun again: the place starts over, and the first read and its highlight stay.
  await page.goto(`/library/${book.id}`);
  await ready(page);
  await page.getByRole("button", { name: "Mark finished" }).first().click();
  await expect.poll(async () => (await kept()).status).toBe("Finished");
  expect((await kept()).finishedOn).toBeTruthy();
  await page.goto(`/library/${book.id}`);
  await ready(page);
  await page.getByRole("button", { name: "Read it again" }).click();
  await expect.poll(async () => (await kept()).status).toBe("Reading");
  await expect(page.getByRole("link", { name: "Read once before" })).toBeVisible();
  await page.goto(`/library/${book.id}/read`);
  await ready(page);
  await expect(where).toContainText("Chapter 1 of 2", { timeout: 20_000 });
  expect(await (await page.request.get(`/books/${book.id}/highlights`)).json()).toHaveLength(1);
  expect(await ours()).toHaveLength(1);
  noProblems(page);
});

test("a book closed with the browser opens at its page there and on another device, and follows whichever read last", async ({ browser }) => {
  const name = unique("Two Devices");
  const laptop = await signUp(browser, name, { viewport: { width: 360, height: 640 } });
  const book = await createBook(laptop, { title: "Moby-Dick", author: "Herman Melville", status: "Reading" });
  await upload(laptop, book.id, "ebook", "moby.epub", "application/epub+zip");
  const place = async (page) => (await (await page.request.get(`/books/${book.id}/place`)).json());
  const open = async (page) => {
    await page.goto(`/library/${book.id}/read`);
    await ready(page);
    await expect(page.locator(".reader-where")).toContainText(/Chapter \d of 2 · page \d+ of/, { timeout: 20_000 });
  };

  await open(laptop);
  await laptop.keyboard.press("ArrowRight");
  await expect(laptop.locator(".reader-where")).toContainText("Chapter 1 of 2 · page 2 of");
  await expect.poll(async () => (await place(laptop)).ebookProgress ?? 0).toBeGreaterThan(0);

  // Closed altogether, keeping what a browser keeps, then opened again.
  const storageState = await laptop.context().storageState();
  await laptop.context().close();
  const again = await (await browser.newContext({ viewport: { width: 360, height: 640 }, storageState })).newPage();
  await open(again);
  await expect(again.locator(".reader-where")).toContainText("Chapter 1 of 2 · page 2 of");

  // Another device, signed in for the first time, opens there too, and reads on.
  const phone = await (await browser.newContext({ viewport: { width: 360, height: 640 } })).newPage();
  await phone.goto("/signin");
  await phone.fill("input[name=email]", emailOf(name));
  await phone.fill("input[name=password]", PASSWORD);
  await Promise.all([phone.waitForURL("**/"), phone.click("button[type=submit]")]);
  await open(phone);
  await expect(phone.locator(".reader-where")).toContainText("Chapter 1 of 2 · page 2 of");
  await phone.getByRole("button", { name: "Contents" }).click();
  await phone.locator(".epub-toc button").nth(1).click();
  await expect.poll(async () => (await place(phone)).ebookChapter).toBe(1);

  await again.reload();
  await ready(again);
  await expect(again.locator(".reader-where")).toContainText("Chapter 2 of 2", { timeout: 20_000 });
});

// Files that look right when they're added, and are broken inside: each says so, with a way on, and none waits forever.
test("a book damaged inside says it can't be opened", async ({ browser }) => {
  const page = await signUp(browser, unique("Unlucky"));
  for (const [file, type, says] of [
    ["no-package.epub", "application/epub+zip", "This EPUB could not be opened."],
    ["no-pages.cbz", "application/vnd.comicbook+zip", "This comic could not be opened."],
    ["cut-short.pdf", "application/pdf", "This PDF could not be drawn here."],
  ]) {
    const book = await createBook(page, { title: file, author: "Someone", status: "Reading" });
    await upload(page, book.id, "ebook", file, type);
    await page.goto(`/library/${book.id}/read`);
    await ready(page);
    const alert = page.getByRole("alert").filter({ hasText: says });
    await expect(alert).toBeVisible({ timeout: 20_000 });
    await expect(alert.locator(`a[href="/books/${book.id}/ebook/file"]`)).toBeVisible();
    await expect(page.getByText("Opening…")).toHaveCount(0);
  }

  const recording = await createBook(page, { title: "Silence", author: "Someone", status: "Reading" });
  await upload(page, recording.id, "audio", "cut-short.mp3", "audio/mpeg");
  await page.goto(`/library/${recording.id}/listen`);
  await ready(page);
  await page.locator(".listen [data-player=toggle]").click();
  await expect(page.locator(".listen [data-show=note]")).toContainText("The recording could not be played.", { timeout: 20_000 });
});
