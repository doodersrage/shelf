import { test, expect } from "@playwright/test";
import { createBook, noProblems, ready, signUp, unique, upload } from "../helpers.mjs";

const phone = { viewport: { width: 390, height: 844 }, hasTouch: true };
const player = (page) => page.evaluate(() => window.shelfPlayer.now());

test("the reader and the player are worked by touch alone", async ({ browser }) => {
  const page = await signUp(browser, unique("Thumbs"), phone);
  const book = await createBook(page, { title: "The Harbour", author: "Someone", status: "Reading" });
  await upload(page, book.id, "ebook", "koreader.epub", "application/epub+zip");
  await upload(page, book.id, "audio", "chapters.m4b", "audio/mp4");

  await page.goto(`/library/${book.id}/read`);
  await ready(page);
  const [stage, where] = [page.locator(".epub-stage"), page.locator(".reader-where")];
  await expect(where).toContainText("Chapter 1 of 2", { timeout: 20_000 });
  const box = await page.locator(".shelf-epub").boundingBox();
  const tap = (across) => page.touchscreen.tap(box.x + box.width * across, box.y + box.height / 2);
  await tap(0.95);
  await expect(where).toContainText("Chapter 2 of 2");
  await tap(0.5);
  await expect(stage).toHaveAttribute("data-chrome", "");
  await page.getByRole("button", { name: "Text settings" }).tap();
  await expect(page.getByRole("dialog", { name: "Text settings" })).toBeVisible();
  await page.getByRole("button", { name: "Larger text" }).tap();
  await expect(page.locator(".stepper output")).toHaveText("115%");
  await page.locator("#reader-settings").getByRole("button", { name: "Close" }).tap();
  await page.getByRole("button", { name: "More" }).tap();
  await expect(page.locator("#epub-panel")).toBeVisible();
  await page.locator("#epub-panel").getByRole("button", { name: "Close" }).tap();
  await page.getByRole("link", { name: "Back to The Harbour" }).tap();
  await page.waitForURL(`**/library/${book.id}`);

  await page.goto(`/library/${book.id}/listen`);
  await ready(page);
  await page.locator(".listen [data-player=next]").tap();
  await expect(page.locator(".listen-chapter")).toHaveText("The Middle Part");
  await page.locator(".listen [data-player=toggle]").tap();
  await expect.poll(async () => (await player(page)).playing).toBe(true);
  await page.locator("summary", { hasText: "Sleep timer" }).tap();
  await page.locator('[data-player=sleep][data-sleep="15"]').tap();
  await expect(page.locator(".sleep-left")).toBeVisible();
  await page.locator(".listen [data-player=toggle]").tap();
  await expect.poll(async () => (await player(page)).playing).toBe(false);
  noProblems(page);
});

test("nothing is shown only under a mouse, and what is pressed on a phone is big enough to press", async ({ browser }) => {
  const page = await signUp(browser, unique("Fingers"), phone);
  const book = await createBook(page, { title: "The Harbour", author: "Someone", status: "Reading" });
  await upload(page, book.id, "ebook", "koreader.epub", "application/epub+zip");
  await upload(page, book.id, "audio", "chapters.m4b", "audio/mp4");

  // A rule for :hover may change how a thing looks, never whether it can be seen.
  const revealing = await page.evaluate(() => {
    const revealing = /^(display|visibility|opacity|content|clip|clip-path|width|height|max-height|max-width|left|right|top|bottom|transform|pointer-events)$/;
    const found = [];
    const look = (rules) => {
      for (const rule of rules) {
        if (rule.selectorText?.includes(":hover")) found.push(...[...rule.style].filter((name) => revealing.test(name)).map((name) => `${rule.selectorText}: ${name}`));
        if (rule.cssRules) look(rule.cssRules);
      }
    };
    for (const sheet of document.styleSheets) look(sheet.cssRules);
    return found;
  });
  expect(revealing).toEqual([]);

  // 24 by 24 at the least, as WCAG 2.2 asks (2.5.8). Links in a line of text, and buttons that look like them, are left out, as it leaves them.
  const small = [];
  for (const path of ["/", "/library", `/library/${book.id}`, `/library/${book.id}/read`, `/library/${book.id}/listen`, "/loans", "/stats", "/journal", "/account"]) {
    await page.goto(path);
    await ready(page);
    if (path.endsWith("/read")) await expect(page.locator(".reader-where")).toContainText("Chapter", { timeout: 20_000 });
    small.push(...await page.evaluate((path) => [...document.querySelectorAll("button:not(.link), summary, select, a.button, a.icon-button, a.chip, input:not([type=hidden])")]
      .filter((element) => element.checkVisibility({ visibilityProperty: true, opacityProperty: true }))
      .map((element) => ({ element, box: (/^(checkbox|radio)$/.test(element.type) && element.closest("label") || element).getBoundingClientRect() }))
      .filter(({ box }) => box.width > 1 && box.height > 1 && (box.width < 23.5 || box.height < 23.5))
      .map(({ element, box }) => `${path} ${element.tagName.toLowerCase()}.${element.className} "${(element.ariaLabel ?? element.textContent).trim().slice(0, 30)}" ${Math.round(box.width)}x${Math.round(box.height)}`), path));
  }

  expect(small, small.join("\n")).toEqual([]);
  noProblems(page);
});

test("a note's box stays in view when a phone's keyboard takes half the window", async ({ browser }) => {
  const page = await signUp(browser, unique("Typist"), phone);
  const book = await createBook(page, { title: "Moby-Dick", author: "Herman Melville", status: "Reading" });
  await upload(page, book.id, "ebook", "moby.epub", "application/epub+zip");
  await page.goto(`/library/${book.id}/read`);
  await ready(page);
  await expect(page.locator(".reader-where")).toContainText("Chapter 1 of 2", { timeout: 20_000 });
  await page.frameLocator(".shelf-epub iframe").first().locator("p").first().evaluate((paragraph) => {
    const range = document.createRange();
    range.setStart(paragraph.firstChild, 0);
    range.setEnd(paragraph.firstChild, 15);
    getSelection().removeAllRanges();
    getSelection().addRange(range);
    document.dispatchEvent(new MouseEvent("mouseup", { bubbles: true }));
  });
  const note = page.locator(".reader textarea");
  await note.tap();
  // As a keyboard that resizes the window does (Android's); one laid over the page, as an iPhone's, needs the phone.
  await page.setViewportSize({ width: 390, height: 420 });
  await expect(note).toBeInViewport({ ratio: 0.9 });
  await page.keyboard.type("Typed with the keyboard up.");
  const keep = page.locator('button:text-is("Highlight")');
  await keep.scrollIntoViewIfNeeded();
  await keep.tap();
  await expect.poll(async () => (await (await page.request.get(`/books/${book.id}/highlights`)).json()).map((mark) => mark.note)).toEqual(["Typed with the keyboard up."]);
});

test("the reader and the player are worked from the keyboard alone, with the focus always to be seen", async ({ browser }) => {
  const page = await signUp(browser, unique("Keys"), { reducedMotion: "reduce" });
  const book = await createBook(page, { title: "The Harbour", author: "Someone", status: "Reading" });
  await upload(page, book.id, "ebook", "koreader.epub", "application/epub+zip");
  await upload(page, book.id, "audio", "chapters.m4b", "audio/mp4");

  // Tab until the wanted thing has the focus, each stop on the way showing where it is.
  const reach = async (wanted) => {
    for (let press = 0; press < 80; press++) {
      await page.keyboard.press("Tab");
      const stop = await page.evaluate(() => {
        const element = document.activeElement;
        if (!element || element === document.body || element.tagName === "IFRAME") return null;
        const style = getComputedStyle(element);
        return { seen: (style.outlineStyle !== "none" && parseFloat(style.outlineWidth) > 0) || style.boxShadow !== "none", what: element.outerHTML.slice(0, 120) };
      });
      if (stop && !stop.seen) throw new Error(`No focus to be seen on ${stop.what}`);
      if (await wanted.evaluate((element) => element === document.activeElement)) return;
    }
    throw new Error("Never reached with Tab");
  };

  await page.goto(`/library/${book.id}/read`);
  await ready(page);
  await expect(page.locator(".reader-where")).toContainText("Chapter 1 of 2", { timeout: 20_000 });
  const contents = page.locator(".epub-top").getByRole("button", { name: "Contents" });
  await reach(contents);
  await page.keyboard.press("Enter");
  const drawer = page.getByRole("navigation", { name: "Contents" });
  await expect(drawer).toBeVisible();
  await reach(drawer.getByRole("button", { name: "The Harbour" }));
  await page.keyboard.press("Enter");
  await expect(page.locator(".reader-where")).toContainText("Chapter 2 of 2");
  await contents.focus();
  await page.keyboard.press("Enter");
  await expect(drawer).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(drawer).toHaveCount(0);

  await page.goto(`/library/${book.id}/listen`);
  await ready(page);
  await reach(page.locator(".listen [data-player=toggle]"));
  await page.keyboard.press("Enter");
  await expect.poll(async () => (await player(page)).playing).toBe(true);
  await reach(page.locator(".listen [data-player=next]"));
  await page.keyboard.press("Enter");
  await expect(page.locator(".listen-chapter")).toHaveText("The Middle Part");

  // Asked for less motion, nothing on the page moves by itself.
  const moving = await page.evaluate(() => [...document.querySelectorAll("*")].filter((element) => {
    const style = getComputedStyle(element);
    return [style.animationDuration, style.transitionDuration].some((all) => all.split(",").some((one) => parseFloat(one) * (one.trim().endsWith("ms") ? 1 : 1000) > 1));
  }).map((element) => element.className || element.tagName));
  expect(moving).toEqual([]);
});
