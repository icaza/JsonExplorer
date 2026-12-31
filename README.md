# JSON Explorer

A lightweight Windows desktop tool to **collect, classify, sort, search and select** the data
in any JSON file. The UI language is en-US.

---

## Part of the Ostium toolset

NetLog Viewer is one of the Ostium tools — see also
[Ostium OSINT Browser](https://github.com/icaza/Ostium-Osint-Browser)

## What it opens

Standard JSON (any top-level value), JSONC (comments, trailing commas), JSON5, JSON Lines / NDJSON, concatenated
values, JSON text sequences, damaged JSON Lines (bad lines skipped and reported), `)]}'` prefixes, JSONP wrappers,
UTF-8 / UTF-16 / UTF-32 (with or without BOM) and Windows-1252 files. Big numbers are kept exactly as written and
duplicate keys are preserved. Drag and drop a file onto the window, or use File > Open / Open from Clipboard.

## Tabs

- **Tree** - lazy, paged tree (500 children per page), value viewer, copy value / key / JSONPath / JSON Pointer,
  expand subtree, save a node, open JSON embedded in a string in a new window.
- **Table** - arrays and objects of records as a sortable, filterable grid (nested objects flattened to `a.b.c`
  columns); export all or selected rows to CSV, TSV, JSON, JSON Lines; "Open cell as table" drills into nested data.
- **Search** - text, whole word, regex, or JSONPath (filters, slices, recursive descent, `match()`, `search()`,
  `length()`, `count()`); search keys, values or both, by value type, inside a chosen node; export results.
- **Overview** - statistics and a classification of every path: types, count, how often it is present, distinct
  values, min / max, size, and what strings look like (date, UUID, email, URL, IP, colour, number or JSON stored as text,
  hash, Base64). Filter by kind, list and count the values of a path, export the schema.

## Dark theme and UI code

The window is built in `JsonExplorer/UI/MainForm.Designer.cs` (`InitializeComponent`): menu, status bar and the four tabs.
Colours, fonts and control styling live in `UI/Theme.cs` (one palette, edit it to retheme the whole app); the flat tab bar
is `UI/NavHost.cs`. The designer file is plain code with lambdas and custom controls, so edit it as text rather than in the
Visual Studio designer.

## Resource use

The file is read once and parsed into a compact in-memory index (no object graph); the tree, grids and viewers
create UI objects only for what is on screen. Searches, sorts and analyses stream over the raw bytes and run on
background threads. Workstation non-concurrent GC with memory conservation, invariant globalization, working-set trim
after loading. Expect roughly 3 to 4 times the file size in memory. Files up to about 1.9 GB are supported.

![WikiMonitor](captures/0.png)

![WikiMonitor](captures/1.png)

![WikiMonitor](captures/2.png)

![WikiMonitor](captures/3.png)

![WikiMonitor](captures/4.png)
