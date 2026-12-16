# 0177 — Editing shaders in the editor: the shader tab and the Slang language

**Status:** Accepted (2026-12-16), the owner's choices; names settled
(docs/naming.md).

## Context

ADR 0176 gave the code editor languages and left shaders for when
shader editing was designed. Nothing in the editor opened a `.slang`
file: shaders were written elsewhere, and their mistakes showed only as
a failed import on the asset.

## Decision

Decided with the owner (2026-12-16):

1. **A shader tab that compiles as you type.** Double-clicking a shader
   opens it in a tab of its own (`ShaderWorkspace`, opener "Edit
   Shader"), its text filling it in the code editor, with its own undo;
   Ctrl+S saves, which reimports it as before (materials using it
   update). When typing pauses (0.4 s), the text is compiled in the
   background as importing it would; the first error's line is marked
   and the error said in the toolbar (a warning if there's no error),
   every diagnostic in its tooltip. No preview in the tab.
2. **Completion from the language, the library, and the file.**
   Keywords, built-in types, intrinsic functions, and material
   attributes (`[Color]`, `[Range]`, …); module names after `import`
   (`crucible.*`, the project's shaders by their path in Assets, and
   the file's neighbours by name); the file's names, and the public
   names of the modules it imports (and those they `__exported import`);
   inside a struct's methods, its fields; after a `.`, the members of
   the type the name before it was declared as, followed through
   members and calls (`input.uv0`, `SurfaceData.defaults(input).albedo`),
   with a vector's components (`x`…`w`, `r`…`a`, `xyz`, `rgb`).
3. **Colour squares on `float3`/`float4` of plain numbers.** A square
   before each `float3(…)` or `float4(…)` whose arguments are all
   numbers from 0 to 1; the numbers are linear, the square shows them
   in sRGB. A click opens the picker (with alpha for a `float4`), which
   writes the colour back as linear numbers (to three decimals, an `f`
   after each if they had one). Vectors that aren't colours
   (`float3(0, 0, 1)`) get one too; it's harmless.
4. **Names:** `SlangLanguage`, `ShaderWorkspace`, "Edit Shader".
5. **Create > Shader** (asked for after the tab, 2026-12-16): the Assets
   panel's Create makes `New Shader.slang` (numbered if taken), one
   material type named after the file with its spaces and other
   characters dropped (`NewShader`, `NewShader2`: a material type's
   generated C# struct needs a name no other shader uses), a `[Color]`
   tint and `PbrShading`, written as one undo step and opened in its tab.

## How it maps

- `ShaderImporter.Check(path, text, assetsFolder)` compiles as the
  import does (same search paths, through `compileMaterialShader`) but
  for SPIR-V only, since what's wrong doesn't depend on the format and
  DXC isn't needed; it returns Slang's errors and warnings. Compiles
  take turns with imports on the native session lock.
- Slang 2026.18 writes diagnostics as a heading (`error[E30015]: …`), a
  location (`--> path:line:col`), and the source quoted with a label
  under carets; `ShaderDiagnostic.Read` takes the label as the message
  when there is one, and reads Slang's older one-line form too. A
  diagnostic in an imported module names that file and marks no line.
- `SlangLanguage` lexes the text (comments, strings, numbers,
  identifiers, preprocessor lines) and reads declarations at the top
  level, in namespaces, and in types' bodies, skipping functions'
  bodies: structs, interfaces, enums, type aliases, fields, methods,
  globals, imports. A name's type is found from its declaration before
  the caret (`T name`; `ConstantBuffer<T>` and structured buffers stand
  for `T`). Imported modules are read from disk and cached by write
  time. In a module that writes `public`, only public names are offered.
- Highlighting: keywords; built-in types, the file's and the imports'
  types, and attributes as `Type`; a name followed by `(` as `Function`;
  a name after `.` as `Property` (or `Function` when called); numbers,
  strings, comments, and preprocessor lines by their kinds.
- Typing opens the list after a `.`, after `[` where an attribute goes,
  in an `import`, and once a word is two characters long, but not where
  a new name is being declared (after a type) or in comments and strings.
- `CodeEditor.PickColor` gained `hasAlpha`, false for a `float3`.
- A module's name after `import` is left uncoloured (it isn't a member).

## Fixed on the way

- **A shader whose file name has a space, a dash, or a leading digit
  didn't compile.** The compiler names the module after its file and
  writes `import <name>;` into the modules it generates for materials'
  entry points, which Slang can't parse for "New Shader". The module is
  now named with anything but letters, digits, and `_` made `_`, and a
  `_` before a leading digit; Slang finds a loaded module by name before
  looking for a file, so the name needn't match one.
- **A change to the importers alone left the editor running the old
  library.** Its copy beside the editor ran after the editor linked, so
  it was skipped when only the importers changed; it's now a step of
  its own (`crucible_editor_importers`) on every build.

## Consequences

- Shaders are edited where they're used, and their mistakes show as
  they're typed rather than when the import fails.
- Completion is lexical, not semantic: no overloads, generics, or
  inferred types (`let`, `var`); a name declared in a scope that has
  closed may still give its type. Slang's language server would do
  better, but it's another dependency to ship.
