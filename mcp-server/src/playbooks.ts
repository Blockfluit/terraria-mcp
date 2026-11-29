import { readdirSync, readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

/**
 * Playbooks: Markdown how-tos in docs/playbooks/ (the single source) for multi-step jobs the LLM composes from the
 * general tools (e.g. a hellevator: dig_column, drain, place, use_item). Served as MCP prompts (playbook-<name>)
 * and by the get_playbook tool. Read from disk on every call, so an edited file needs no rebuild.
 */
export const PLAYBOOK_DIR = resolve(dirname(fileURLToPath(import.meta.url)), "../../docs/playbooks");

export interface Playbook {
  name: string;
  title: string;
  text: string;
}

export function listPlaybooks(dir = PLAYBOOK_DIR): Playbook[] {
  let files: string[] = [];
  try {
    files = readdirSync(dir).filter((f) => f.endsWith(".md")).sort();
  } catch {
    return [];
  }
  return files.map((f) => {
    const text = readFileSync(resolve(dir, f), "utf8");
    const heading = /^#\s+(.+)$/m.exec(text)?.[1]?.trim() ?? f;
    return { name: f.replace(/\.md$/, ""), title: heading.replace(/^Playbook:\s*/i, ""), text };
  });
}

export function getPlaybook(name: string, dir = PLAYBOOK_DIR): Playbook | undefined {
  const n = name.trim().toLowerCase().replace(/\.md$/, "");
  return listPlaybooks(dir).find((p) => p.name === n);
}
