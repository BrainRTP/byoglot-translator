import { expect, test } from "./fixtures";

test("deleting a template preserves a different default template", async ({ paired }) => {
  await paired.worker.evaluate(async () => {
    const { globals } = await chrome.storage.local.get("globals");
    await chrome.storage.local.set({
      globals: { ...(globals as object), defaultTemplateId: "keep" },
      siteRules: [
        { id: "a", pattern: "keep.example", templateId: "keep" },
        { id: "b", pattern: "gone.example", templateId: "gone" },
      ],
      templates: [
        { id: "builtin-default", name: "Plain translation", builtin: true, settings: {} },
        { id: "keep", name: "Keep me", builtin: false, settings: {} },
        { id: "gone", name: "Delete me", builtin: false, settings: {} },
      ],
    });
  });
  const page = await paired.context.newPage();
  page.on("dialog", (dialog) => void dialog.accept());
  await page.goto(`chrome-extension://${paired.id}/options.html`);

  const editor = page.locator("#templates");
  await editor.getByRole("button", { name: "Delete me" }).click();
  await editor.getByRole("button", { name: "Delete", exact: true }).click();

  await expect
    .poll(() =>
      paired.worker.evaluate(async () => {
        const { templates, siteRules } = await chrome.storage.local.get(["templates", "siteRules"]);
        return {
          ids: (templates as { id: string }[]).map((t) => t.id),
          rules: (siteRules as { templateId: string }[]).map((r) => r.templateId),
        };
      }),
    )
    .toEqual({ ids: ["builtin-default", "keep"], rules: ["keep"] });
});
