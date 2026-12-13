import { openPopup, seedProvider } from "./extension";
import { expect, test } from "./fixtures";
import { startMockProvider } from "./mock-provider";

test("the pre-prompt stays in view without expanding the popup past 580px", async ({
  paired,
  mock,
}) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);
  await popup.setViewportSize({ width: 360, height: 580 });
  await popup.getByRole("button", { name: "Pre-prompt" }).click();
  await expect(popup.getByRole("textbox", { name: "Pre-prompt" })).toBeInViewport({ ratio: 1 });
  expect(await popup.evaluate(() => document.documentElement.scrollHeight)).toBeLessThanOrEqual(
    580,
  );
});

test("changing language only restarts an active page and reuses cached translations", async ({
  paired,
  mock,
}) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);
  const language = popup.getByRole("combobox", { name: "Translate to" });
  const requests = () => mock.requests.filter((r) => r.path.endsWith("/generate/text")).length;
  await language.selectOption("fr");
  await expect(popup.getByText("modified", { exact: true })).toBeVisible();
  expect(requests()).toBe(0);
  await popup.getByRole("button", { name: "Translate page" }).click();
  await expect(page.locator("#sel")).toContainText("[fr] A small sentence");
  await expect(popup.getByRole("progressbar")).toBeHidden();
  await page.evaluate(() => {
    const frame = document.createElement("iframe");
    frame.src = "/fixtures/other.html";
    document.body.append(frame);
  });
  const other = page.frameLocator("iframe").locator("#other");
  await expect(other).toHaveText("You reached the other page.");
  await language.selectOption("de");
  await expect(page.locator("#sel")).toContainText("[de] A small sentence");
  await expect(page.locator("#pic")).toHaveAttribute("alt", "[de] A sleeping cat");
  await expect(popup.getByRole("progressbar")).toBeHidden();
  await expect(other).toHaveText("You reached the other page.");
  const before = requests();
  await language.selectOption("fr");
  await expect(page.locator("#sel")).toContainText("[fr] A small sentence");
  await expect(popup.getByRole("progressbar")).toBeHidden();
  expect(requests()).toBe(before);
  await popup.getByRole("button", { name: "Show original" }).click();
  await expect(page.locator("#sel")).toHaveText(
    "A small sentence that we will select for the card.",
  );
});

test("changing language during a translation discards old replies", async ({ paired, mock }) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);
  const pending = Promise.withResolvers<void>();
  mock.generateGate = pending.promise;
  try {
    await popup.getByRole("button", { name: "Translate page" }).click();
    await expect
      .poll(() => mock.requests.some((r) => r.path.endsWith("/generate/text")))
      .toBe(true);
    await expect(popup.getByRole("progressbar")).toBeVisible();
    delete mock.generateGate;
    await popup.getByRole("combobox", { name: "Translate to" }).selectOption("de");
    await expect(page.locator("#sel")).toContainText("[de] A small sentence");
  } finally {
    pending.resolve();
  }
  await expect(popup.getByRole("progressbar")).toBeHidden();
  await expect(page.locator("#content")).not.toContainText("[ru]");
  await expect(page.locator("#pic")).toHaveAttribute("alt", "[de] A sleeping cat");
});

test("the saved language takes effect even if the popup misses the reply", async ({
  paired,
  mock,
}) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page, () => {
    const send = chrome.runtime.sendMessage.bind(chrome.runtime);
    chrome.runtime.sendMessage = (msg, reply) =>
      send(msg, msg.type === "setTabSettings" ? () => {} : reply);
  });
  await popup.getByRole("button", { name: "Translate page" }).click();
  await expect(page.locator("#sel")).toContainText("[ru] ");
  await popup.getByRole("combobox", { name: "Translate to" }).selectOption("de");
  await expect(page.locator("#sel")).toContainText("[de] A small sentence");
});

test("the toolbar popup opens at full width", async ({ paired, mock }) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  await page.bringToFront();
  await paired.worker.evaluate(() => chrome.action.openPopup());
  const cdp = await paired.context.newCDPSession(page);
  const { targetInfos } = await cdp.send("Target.getTargets");
  const target = targetInfos.find((t) => t.url === `chrome-extension://${paired.id}/popup.html`);
  if (!target) throw new Error("toolbar popup not found");
  // Toolbar popups are not exposed as Playwright pages; inspect the real viewport via CDP.
  const { sessionId } = await cdp.send("Target.attachToTarget", { targetId: target.targetId });
  let id = 0;
  const width = () =>
    new Promise<number>((resolve, reject) => {
      const requestId = ++id;
      const receive = (event: { sessionId: string; message: string }) => {
        const reply = JSON.parse(event.message);
        if (event.sessionId !== sessionId || reply.id !== requestId) return;
        cdp.off("Target.receivedMessageFromTarget", receive);
        if (reply.error) reject(new Error(reply.error.message));
        else resolve(reply.result.result.value);
      };
      cdp.on("Target.receivedMessageFromTarget", receive);
      void cdp
        .send("Target.sendMessageToTarget", {
          sessionId,
          message: JSON.stringify({
            id: requestId,
            method: "Runtime.evaluate",
            params: { expression: "window.innerWidth" },
          }),
        })
        .catch(reject);
    });
  await expect.poll(width).toBe(360);
});

test("the popup still fits a narrow mobile viewport", async ({ paired, mock }) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);
  await popup.setViewportSize({ width: 320, height: 700 });
  await expect(popup.getByRole("combobox", { name: "Translate to" })).toBeVisible();
  expect((await popup.locator("main.pop").boundingBox())?.width).toBe(320);
  expect(await popup.evaluate(() => document.documentElement.scrollWidth)).toBe(320);
});

test("model and mode rows share the same columns", async ({ paired, mock }) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);

  const effort = popup.getByRole("combobox", { name: "Effort" });
  const lang = popup.getByRole("combobox", { name: "Translate to" });
  await expect(lang).toBeVisible();

  const [a, b] = await Promise.all([effort.boundingBox(), lang.boundingBox()]);
  expect(a?.x).toBe(b?.x);
  expect(a?.width).toBe(b?.width);
});

test("the effort list opens under its field and stays inside the popup", async ({
  paired,
  mock,
}) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);

  const effort = popup.getByRole("combobox", { name: "Effort" });
  await effort.click();
  const first = effort.getByRole("option").first();
  await expect(first).toBeVisible();

  const field = await effort.boundingBox();
  const option = await first.boundingBox();
  if (!field || !option) throw new Error("no boxes");
  const width = popup.viewportSize()?.width ?? 0;
  const below = option.y >= field.y + field.height;
  const above = option.y + option.height <= field.y;
  expect(below || above).toBe(true);
  expect(option.x).toBeGreaterThanOrEqual(field.x);
  expect(option.x + option.width).toBeLessThanOrEqual(width);
});

test("the popup is usable before a slow status check returns", async ({ ext, mock }) => {
  const provider = await startMockProvider({ modelsDelayMs: 3000 });
  try {
    await seedProvider(ext.worker, provider);
    const page = await ext.context.newPage();
    await page.goto(`${mock.url}/fixtures/article.html`);
    const popup = await openPopup(ext, page);
    await expect(popup.getByRole("button", { name: "Translate page" })).toBeEnabled({
      timeout: 1000,
    });
    expect((await popup.locator("main.pop").boundingBox())?.width).toBe(360);
    await expect(popup.getByText("Checking...")).toBeVisible();
    await expect(popup.getByText("Connected", { exact: true })).toBeVisible({ timeout: 10_000 });
  } finally {
    await provider.stop();
  }
});

test("a failing model list still shows the settings", async ({ paired, mock }) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page, () => {
    const send = chrome.runtime.sendMessage.bind(chrome.runtime);
    chrome.runtime.sendMessage = ((msg: { type?: string }, cb: (r: unknown) => void) => {
      if (msg?.type !== "models") return send(msg, cb);
      Object.defineProperty(chrome.runtime, "lastError", {
        configurable: true,
        get: () => ({ message: "e2e" }),
      });
      cb(undefined);
      Reflect.deleteProperty(chrome.runtime, "lastError");
      (window as unknown as { modelsRejected: boolean }).modelsRejected = true;
    }) as never;
  });
  await popup.waitForFunction(
    () => (window as unknown as { modelsRejected?: boolean }).modelsRejected,
  );
  await expect(popup.getByRole("combobox", { name: "Translate to" })).toBeVisible();
  await expect(popup.getByRole("combobox", { name: "Model" })).toBeVisible();
  await expect(popup.getByRole("combobox", { name: "Model" }).locator("optgroup")).toHaveCount(0);
  await expect(popup.getByText("Could not load the popup")).toHaveCount(0);
});

test("popup switches the selection mode", async ({ paired, mock }) => {
  const page = await paired.context.newPage();
  await page.goto(`${mock.url}/fixtures/article.html`);
  const popup = await openPopup(paired, page);
  const group = popup.getByRole("group", { name: "Selection translation" });
  await group.getByRole("button", { name: "In place" }).click();
  await expect(group.getByRole("button", { name: "In place" })).toHaveAttribute(
    "aria-pressed",
    "true",
  );

  const options = await paired.context.newPage();
  await options.goto(`chrome-extension://${paired.id}/options.html`);
  const saved = options.getByRole("group", { name: "Selection translation" });
  await expect(saved.getByRole("button", { name: "In place" })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
});
