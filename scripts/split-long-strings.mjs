#!/usr/bin/env node
// Splits long one-line string literals (tool descriptions in mcp-server/src/tools.ts) into one sentence per line,
// joined with "+", so two branches that edit different sentences of the same description merge without a conflict.
// The string values stay byte-identical (the generated docs/MCP-tools.md check proves it).
// Usage: node scripts/split-long-strings.mjs [--check] FILE...   (--check: exit 1 if a file would change)
import fs from "node:fs";

const MIN = 160; // only lines longer than this are split

/** Splits one double- or single-quoted literal body at sentence ends (". ", "; ", ": " followed by a capital or digit
 * aren't needed: ". " / "? " / "! " / "): " are enough) without breaking an escape sequence. */
export function splitBody(body) {
  const parts = [];
  let cur = "";
  for (let i = 0; i < body.length; i++) {
    const ch = body[i];
    cur += ch;
    if (ch === "\\" && i + 1 < body.length) { cur += body[++i]; continue; }
    const sentenceEnd = (ch === "." || ch === "?" || ch === "!" || ch === ";") && cur.length >= 40;
    const longClause = ch === "," && cur.length >= 240; // very long sentences break at a comma too
    if ((sentenceEnd || longClause) && body[i + 1] === " ") {
      cur += " "; i++;
      parts.push(cur); cur = "";
    }
  }
  if (cur) parts.push(cur);
  return parts;
}

/** A line that is (indent)(prefix)"literal"(suffix) with one plain literal: returns its pieces, else null. */
export function splitLine(line) {
  if (line.length <= MIN) return null;
  const m = /^(\s*)(.*?)(["'])((?:\\.|(?!\3)[^\\])*)\3(.*)$/.exec(line);
  if (!m) return null;
  const [, indent, prefix, q, body, suffix] = m;
  if (prefix.includes('"') || prefix.includes("'") || prefix.includes("`") || /["'`]/.test(suffix)) return null; // one literal only
  if (prefix.trim().startsWith("//") || prefix.trim().startsWith("*")) return null; // comments
  const parts = splitBody(body);
  if (parts.length < 2) return null;
  const pad = indent + (prefix.trim() ? "  " : "");
  const out = [];
  parts.forEach((p, i) => {
    const lit = q + p + q;
    if (i === 0) out.push(indent + prefix + lit + " +");
    else if (i < parts.length - 1) out.push(pad + lit + " +");
    else out.push(pad + lit + suffix);
  });
  return out;
}

export function splitSource(src) {
  return src.split("\n").flatMap((l) => splitLine(l) ?? [l]).join("\n");
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const args = process.argv.slice(2);
  const check = args[0] === "--check" && args.shift();
  let changed = 0;
  for (const f of args) {
    const s = fs.readFileSync(f, "utf8"), t = splitSource(s);
    if (s !== t) { changed++; if (!check) fs.writeFileSync(f, t); console.log(`${check ? "would split" : "split"}: ${f}`); }
  }
  process.exit(check && changed ? 1 : 0);
}
