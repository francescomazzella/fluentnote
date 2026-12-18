// Generates diffs with node-simperium's jsondiff, the reference the C# port follows.
// Usage: node gen.js <path to jsondiff.js> <output.json>
const { JSONDiff } = require(process.argv[2]);
const plain = new JSONDiff({ list_diff: false });
const lists = new JSONDiff({ list_diff: true });
const long = "Line one\n".repeat(200);
const cases = [
  ["edit middle", { content: "Groceries\nmilk\nbread" }, { content: "Groceries\nmilk\neggs\nbread" }],
  ["edit start", { content: "hello world" }, { content: "Hello world" }],
  ["delete everything", { content: "gone" }, { content: "" }],
  ["from empty", { content: "" }, { content: "new note" }],
  ["emoji", { content: "smile 😀 here" }, { content: "smile 😀😀 there 🎉" }],
  ["emoji replaced", { content: "a😀b" }, { content: "a😃b" }],
  ["accents and cjk", { content: "café naïve" }, { content: "Café naïveté 日本語" }],
  ["reserved characters", { content: "a/b?c#d" }, { content: "a/b?c#d %20 %25 & = + $ , ; : @ ~ ' ( ) *" }],
  ["crlf", { content: "one\r\ntwo" }, { content: "one\r\ntwo\r\nthree" }],
  ["long", { content: long }, { content: long.replace("Line one\n", "Line zero\n") + "end" }],
  ["fields", { content: "x", deleted: false, systemTags: [], modificationDate: 1700000000.5 }, { content: "x", deleted: true, systemTags: ["pinned"], modificationDate: 1700000100.25, publishURL: "" }],
  ["removed field", { content: "x", shareURL: "abc" }, { content: "x" }],
  ["nested object", { meta: { a: 1, b: { c: "deep" } } }, { meta: { a: 2, b: { c: "deeper", d: true } } }],
  ["tags added", { tags: ["home"] }, { tags: ["home", "work", "travel"] }],
  ["tags removed", { tags: ["a", "b", "c", "d"] }, { tags: ["a", "c"] }],
  ["tag renamed", { tags: ["a", "Work", "c"] }, { tags: ["a", "work", "c"] }],
  ["many tags", { tags: ["t0","t1","t2","t3","t4","t5","t6","t7","t8","t9","t10","t11","t12"] }, { tags: ["t0","t1","t2","t3","t4","t5","t6","t7","t8"] }],
  ["many tags added", { tags: ["t0","t1","t2","t3","t4","t5","t6","t7","t8"] }, { tags: ["t0","t1","t2","t3","t4","t5","t6","t7","t8","t9","t10","t11","t12"] }],
  ["list of objects", { items: [{ n: "a" }, { n: "b" }] }, { items: [{ n: "a" }, { n: "B", x: 1 }, { n: "c" }] }],
];
const out = [];
for (const [name, from, to] of cases) {
  for (const [mode, differ] of [["replace lists", plain], ["list diffs", lists]]) {
    const diff = differ.object_diff(from, to);
    const applied = differ.apply_object_diff(from, diff);
    // The reference sorts list indexes as text, so "10" comes before "9"; such cases are kept, marked
    const referenceBroken = JSON.stringify(applied) !== JSON.stringify(to);
    out.push({ name: `${name} (${mode})`, from, to, diff, referenceBroken });
  }
}
require("fs").writeFileSync(process.argv[3], JSON.stringify(out, null, 1));
console.log(`${out.length} cases`);
