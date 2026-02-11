# C# Code Style and EditorConfig

All C# files must conform to the [`.editorconfig`](../.editorconfig) at the repo root. The file is
the source of truth for all C# style rules. Key things to be aware of:

- Always qualify instance fields, properties, methods, and events with `this.`
- Omit access modifiers where they are the default (e.g., `public` on interface members)
- Mark fields `readonly` whenever possible
- Prefer primary constructors where applicable (IDE0290)
- Do **not** prefix instance fields with `_` (underscore) — use plain `camelCase`
- Every `.cs` file must start with the copyright header:

  ```csharp
  // Copyright (c) Microsoft Corporation.
  // Licensed under the MIT License.
  ```

## Validation

Run from the repo root:

```bash
dotnet format DurableTaskMcp.slnx --verify-no-changes
```

All issues must be resolved before the change is considered complete.

---

# Markdown Linting and Formatting

All `.md` files in this repository must pass
[markdownlint](https://github.com/DavidAnson/markdownlint) with the configuration defined in
`.markdownlint.json` at the repo root.

## Rules

When creating or editing any Markdown file, follow these conventions:

1. **Line length** — Keep lines to **100 characters** or fewer (MD013). Lines inside tables and code
   blocks are exempt. **Fill prose lines as close to 100 characters as possible.** Do NOT wrap at
   78–80 characters — that wastes horizontal space. The target line width is 100, not 80.
2. **Fenced code blocks** — Always specify a language identifier (e.g., `` ```csharp ``, `` ```json
   ``, `` ```bash ``, `` ```text ``). Use `text` for plain-text or ASCII-diagram blocks (MD040).
3. **Blank lines around headings** — Leave one blank line before and after every heading (MD022).
4. **Blank lines around lists** — Leave one blank line before and after every list (MD032).
5. **Blank lines around fenced code blocks** — Leave one blank line before and after every fenced
   code block (MD031).
6. **No bare URLs** — Wrap URLs in angle brackets (`<url>`) or use a Markdown link `[text](url)`
   (MD034).
7. **Table formatting** — Use the `| --- |` style for separator rows. Do not use compact pipe
   style (MD060).
8. **Sibling heading uniqueness** — Headings at the same level under the same parent should be
   unique (MD024).
9. **Trailing whitespace** — Remove trailing spaces from lines (MD009).
10. **Single trailing newline** — End every file with exactly one newline character (MD047).

## Validation

Run the linter from the repo root:

```bash
npx markdownlint-cli "**/*.md"
```

All warnings must be resolved before the change is considered complete. The repo-level
`.markdownlint.json` configuration is the source of truth for any rule overrides.
