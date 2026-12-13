import { LANGUAGE_NAMES } from "../../lib/settings/languages";

export function translate(prompt: string): string {
  const input = prompt.lastIndexOf("\nINPUT:\n");
  if (input >= 0) {
    const target = /^Translate from .+ to ([^.]+)\./m.exec(prompt)?.[1];
    const code = Object.keys(LANGUAGE_NAMES).find((key) => LANGUAGE_NAMES[key] === target);
    const segments = JSON.parse(prompt.slice(input + "\nINPUT:\n".length)) as Record<
      string,
      string
    >;
    return JSON.stringify(
      Object.fromEntries(Object.entries(segments).map(([id, text]) => [id, `[${code}] ${text}`])),
    );
  }
  const marker = "\n\nTEXT:\n";
  return `[ru] ${prompt.slice(prompt.lastIndexOf(marker) + marker.length)}`;
}
