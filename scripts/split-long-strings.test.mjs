// node --test scripts/split-long-strings.test.mjs
import test from "node:test";
import assert from "node:assert/strict";
import { splitLine, splitSource } from "./split-long-strings.mjs";

const evalLit = (lines) => Function(`return ${lines.join("\n").replace(/^\s*[a-z_]+: /, "").replace(/,\s*$/, "")}`)();

test("a long description line becomes one sentence per line with the same value", () => {
  const s = "First sentence is long enough to split here. Second one has an escaped \\\"quote\\\". " +
    "Third, with a comma, ends the description and makes the line long enough to be split at all.";
  const line = `      "${s}",`;
  const out = splitLine(line);
  assert.ok(out.length >= 2);
  assert.equal(evalLit(out), s.replace(/\\"/g, '"'));
  assert.ok(out.at(-1).endsWith('",'));
});

test("short lines, comments and lines with two literals stay as they are", () => {
  assert.equal(splitLine('  "short. text",'), null);
  assert.equal(splitLine("  // " + "A comment sentence. ".repeat(20)), null);
  assert.equal(splitLine(`  f("${"a. ".repeat(60)}", "b")`), null);
});

test("splitting is idempotent", () => {
  const src = `x = "${"This sentence is long enough to be split. ".repeat(8)}";`;
  assert.equal(splitSource(splitSource(src)), splitSource(src));
});
