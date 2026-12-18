# Fixtures

`jsondiff-reference.json` holds diffs made by node-simperium's jsondiff (npm `simperium` 1.1.4,
`lib/simperium/jsondiff/jsondiff.js`), the code the other Simplenote apps sync with, both with list diffs off (how
node-simperium is set up) and on. Each case has the two versions (`from`, `to`) and the reference's `diff`;
`JsonDiffTests` checks that our port applies every one.

`referenceBroken` marks a case the reference itself applies wrongly: it sorts list indexes as text, so additions past
the tenth item land out of order. Our port sorts them as numbers and gets `to`.

To regenerate, with Node.js:

```sh
npm pack simperium && tar -xzf simperium-*.tgz
node gen.js package/lib/simperium/jsondiff/jsondiff.js jsondiff-reference.json
```

where `gen.js` builds the cases with `new JSONDiff({ list_diff })`, `object_diff(from, to)` and `apply_object_diff`.
