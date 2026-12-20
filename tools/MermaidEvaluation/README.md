# Server-side Mermaid evaluation

19 December 2026 · [#53](https://github.com/NitroDevs/lapillos/issues/53) · [#13](https://github.com/NitroDevs/lapillos/issues/13)

**Go for a limited preview in [#54](https://github.com/NitroDevs/lapillos/issues/54).** All three examples conveyed
the intended relationships. Start with flowcharts, sequences and timelines. Keep the source available and give the
reader a way to expand the image. Do not expose unrestricted rendering of arbitrary Mermaid.

## What the reader sees

Chromium, 320 CSS pixels on the left and intrinsic size on the right. These are static images outside the app.
The examples and edge cases are in [Program.cs](Program.cs).

![Flowchart, sequence, timeline and wrapped label at two sizes](comparison.png)

| Example | SVG viewBox size | Reading check |
| --- | --- | --- |
| Repository | 496 × 144 | The client reaches SQLite and the model through the API. Both arrowheads are visible. |
| Request | 566 × 363 | The return arrows are dashed. Wikipedia replies before Lapillos streams the explanation. |
| History | 706 × 383 | All three years align with their events. Spacing shows order, not elapsed time. The first label has poor contrast. |
| Long label | 465 × 94 | The first node wraps onto three lines without clipping. |

At 320 px the timeline shrinks to 45% and the sequence to 57%. Use a light backing, accessible text alternative,
readable source and a keyboard-operated expanded view with scrolling. Check contrast before shipping timelines.

## Lapillos presentation

The comparison above uses the original library colours. The app applies the paper, ink and mineral palette
after validating the SVG. The same tint joins each timeline date to its events. The renderer keeps its measured
font and layout. For these examples, removing colour values leaves identical SVG elements and attributes.

![Flowchart, sequence and timeline with the Lapillos palette](lapillos.png)

## Where the renderer needs limits

- An unclosed node failed at line 2, column 4. Unsupported zenuml failed at line 1, column 1.
  The image node warned about img, w and h and omitted the picture. A callback warned and disappeared.
  Fall back to source on warnings or errors rather than silently losing meaning.
- The HTTPS click case emitted an anchor with href without warning. A dark init directive changed the output
  without warning. Disallow configuration, callbacks, links and remote resources. Validate the resulting SVG
  against a small allowlist of drawing elements and attributes before display. Reject unexpected references,
  active content and embedded markup. No network isolation guarantee follows from the image example.
- Use an image with a revocable blob URL under the existing img-src policy. Keep SVG out of the page DOM and
  avoid navigable SVG endpoints. [MDN explains the restrictions specific to SVG image contexts](https://developer.mozilla.org/en-US/docs/Web/SVG/Guides/SVG_as_an_image).
- The harness skipped 20,017 characters before parsing at a trial ceiling of 4,000. A 120-node chain below
  that ceiling still produced a 13,194-unit-wide viewBox and 67,837 SVG characters in 6 ms on one local run.
  Bound input, graph size, output bytes and dimensions separately. Limit concurrent work and isolate rendering
  in a worker with enforceable time and memory limits before accepting untrusted input. Dropping a timed-out
  request alone does not stop synchronous layout. The harness measures examples and does not enforce these safeguards.

## Reproduce

Run from the repository root. This standalone console project uses fixed fixtures, outside the app and solution.
The [MIT-licensed package](https://www.nuget.org/packages/Meziantou.Framework.Mermaid/1.0.14) supplies managed
parsing and layout without a browser on the server. Its eight transitive Meziantou packages and the direct
dependency were published by 11 December, satisfying the seven-day rule. The project has its own lock file.

```powershell
dotnet restore tools/MermaidEvaluation --locked-mode
dotnet run --project tools/MermaidEvaluation --no-restore
```

The console reports timings, warnings, links and dimensions. Inspect repository, request, history and long SVGs
under bin/Debug/net11.0 in this project as images at 320 px and natural width. The comparison above is a manual
capture. Timings include first-use costs and are observations, not service limits.
