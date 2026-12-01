# Background Syntax Highlighting

Status: implemented 2026-10-27.

## Problem

Opening a file paid for syntax highlighting on the UI thread, before the first paint:

| Step | Cost |
|---|---|
| `RegistryOptions` + `Registry` + theme, in the `DocsCanvas` field initialiser | 53 ms, with or without code in the document |
| First C# grammar load | 12 ms |
| First tokenisation of a C# block (JIT, Oniguruma regex compilation) | ~75 ms for 40 lines |

## Design

`SyntaxHighlighter` keeps its one entry point, `Tokenize(language, lines)`, and its content-addressed
token cache. Two things changed behind it.

**The engine is built on first use.** The constructor only records the theme. `SetTheme` bumps a
generation number instead of rebuilding, and the engine rebuilds on the next call that needs it. A
document with no language-tagged fence never builds it.

**Background mode, switched on by setting `TokensReady`.** DocsCanvas sets it; tests and other
callers that leave it null get the old synchronous behaviour.

- The first block of each language goes to a single worker (`Task.Run`, draining a queue) and
  `Tokenize` returns null. The block draws in the plain code colour.
- When the queue drains, the worker raises `TokensReady` once. DocsCanvas marshals it to the
  dispatcher and calls `InvalidateLayout`; the re-parse hits the cache. Tokens only change
  colours, so the re-layout moves nothing.
- After a language has been through the worker it is *warm*, and later blocks in it are
  tokenized synchronously. This prevents the edited line from flashing uncoloured on each keystroke.

## Threading

- `_engineLock` guards the TextMate objects (`_options`, `_registry`, `_theme`, `_grammarCache`)
  and every call into them. TextMate grammars are not thread-safe.
- `_stateLock` guards the token cache, the warm set, the queue and the generation number. It is
  never held across a TextMate call, so the UI thread doesn't wait behind a tokenisation for a
  cache lookup.
- When a warm-language call finds `_engineLock` taken by the worker, it queues the block rather
  than blocking, using `Monitor.TryEnter`.
- Work queued before a theme change is dropped by generation number, both when it is dequeued
  and when its result would be stored.

## Known edge

The print path reuses the screen's parse. A print issued within the first ~100 ms after opening,
before the worker reports, would print code uncoloured. Print is due to be reworked
wholesale (see the printing-deferred note), so it was left alone.

A theme change shows code uncoloured until the new theme's tokens arrive, rather than in the old
theme's colours. On a Light↔Dark switch, the old colours would be wrong for the new background.

## Measured (Viewer, Debug, median of 7 cold launches)

| Document | Before: until UI idle | After |
|---|---|---|
| No code (`Hard Line Break Handling.md`) | 1059 ms | 1004 ms |
| C# blocks (`Implementation_Examples.md`) | 1220 ms | 978 ms |
| README (xml, C#, bash blocks) | 1225 ms | 945 ms |
