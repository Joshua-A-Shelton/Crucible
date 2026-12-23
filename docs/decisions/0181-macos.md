# 0181 — macOS

**Status:** Accepted (2026-12-18), the owner's choices. Amends ADR 0008.
The port is written without a Mac; nothing in it has run on Apple
hardware yet.

## Context

ADR 0008 limited Crucible to Slag's platforms: Windows and Linux on x64.
Slag 2.0 (Slag ADR 0074, its `metal` branch) adds Metal 4 on macOS 26 on
Apple silicon, and the owner moved Crucible onto that branch (ADR 0180)
to support Apple hardware. The owner has no Mac yet. Slag's own first run
on one (an M1 Pro, 2026-12-15) failed 9 of 112 tests in code written
without hardware, so a port written blind is expected to need a round of
fixes on its first run.

Crucible's ground at the start:

- SIMD has a NEON path (`Simd.h`); ARM64 compiles.
- Platform code is split per OS (`PlatformWindows.cpp`, `PlatformX11.cpp`);
  about 20 C++ files and 25 C# files branch on the OS.
- Every dependency builds on macOS; DXC is used only for D3D12's shaders.
- NativeAOT can't compile for another OS, which is why each package is
  built on its own OS, on this machine or another through remote builds
  (ADR 0146). Each editor imports shaders only in the formats of the
  packages it can build.
- Engine shaders read resources straight from `ResourceDescriptorHeap`
  (14 modules in `shaders/crucible`); Metal needs Slag's slot accessors
  (`slag.slang`). Games' material and sprite shaders go through the
  engine's modules and don't touch the heaps.

## Decision

Decided with the owner (2026-12-18):

1. **macOS is a platform, for games and the editor together.** macOS 26
   or later on Apple silicon (Slag's floor), Metal only (Slag has no
   MoltenVK path). The editor's 1:1 feature parity (CLAUDE.md §3) extends
   to macOS. The owner chose this over games first and the editor after,
   and over games only.
2. **Ported now, without hardware, tested later.** The owner chose this
   over making the shaders Mac-ready first and waiting for a Mac for the
   rest, and over waiting for hardware. Code is written to run, checked
   where it can be (builds, the shaders' D3D12 and Vulkan output, CI
   below), and fixed on the first runs on a Mac.
3. **Mac games are packaged on a Mac:** by the editor on a Mac, or from
   Windows or Linux through a remote build to a Mac (ADR 0146), as the
   two already do for each other. Apple's metallib compiler and NativeAOT
   both need macOS. The Mac editor imports metallibs only and builds
   Windows and Linux packages through remote builds.
4. **Shaders read resources through Slag's slot accessors** on every
   backend, so one source builds for all three; D3D12 and Vulkan output is
   unchanged (Slag ADR 0074), so the suites on Windows and Linux check the
   conversion.
5. **Material parameters can't be arrays** (refused on every backend, so a
   material builds everywhere). Slang's Metal output loads an array with
   one `as_type<array<...>>` cast, which Apple's compiler rejects. The
   owner chose this over generating per-element loads and over waiting for
   a Slang fix, and wants it rechecked regularly: it's listed in
   docs/open-items.md's "Recheck before every release". The rest of the
   array path stays (C#'s inline arrays, the Inspector's fixed-length
   lists, material files' arrays) for when they come back. Unreal's and
   Unity's material parameters have no arrays either.
6. **CI: a macOS build on demand.** A GitHub Actions workflow started by
   hand builds Crucible on a hosted macOS runner and runs the GPU-free
   tests. Hosted runners have no Metal 4 (Slag ADR 0073), so nothing
   renders there; it catches compile and link errors before a Mac is at
   hand. Chosen over every push (macOS minutes cost ten times Linux's)
   and over no CI.
7. **Signing: ad-hoc now, Developer ID later.** Packages and the editor
   are ad-hoc signed, which runs on the machine that built them and on
   test Macs after the user allows it. Developer ID signing and
   notarization, which need a paid Apple Developer account, come when a
   game ships to players.

Names users see (the `.app` bundles, folders under `~/Library`, any
new option) are asked about as the port reaches them.

## The port

In this order, each step building on the one before; each is checked on
Windows and Linux as it lands, and on a Mac when one is at hand:

1. **Shaders:** the engine's modules read through `slag.slang`'s
   accessors; the importer gains a Metal target (`slangc -target metal`,
   then Apple's `metal` into a metallib) on macOS; material arrays refused
   (done with this ADR).
2. **The build:** CMake for macOS (Apple clang, arm64, the Metal backend,
   `.dylib`s, rpaths), the .NET runtime identifier `osx-arm64` for JIT and
   NativeAOT, the launcher.
3. **The core's platform code:** an SDL window with a Metal view
   (`slag::WindowKind::MetalLayer`), module loading, memory, jobs,
   logging, crash handling (signals and Mach exceptions), file
   locations.
4. **The editor:** OS checks in C#, file dialogs and the system's apps,
   the trash, remote builds to and from a Mac.
5. **Packaging:** `.app` bundles for games, ad-hoc signed; the editor as
   an `.app`.
6. **CI:** the on-demand macOS workflow.
7. **A Mac run script,** like Slag's `tools/run-mac-tests.sh`: one command
   that builds and tests both presets on a borrowed Mac and zips the
   results.

## Progress

- **2026-12-18, step 1, shaders.**
  - Every engine shader (the 14 modules in `shaders/crucible` that touch
    the heaps) and the test shaders read through `slag.slang`'s
    accessors: `heapResource<T>(slot)`, `heapSampler<T>(slot)`, and
    `nonUniform(slot)` for `NonUniformResourceIndex`. Games' material and
    sprite shaders needed nothing. The manual (§11.7) tells render steps'
    shaders to do the same.
  - `slag.slang` comes from the pinned Slag: CMake copies it into
    `generated/shaders/` (`CRUCIBLE_SLAG_SHADER_DIR`), shaderfax and the
    tests search there, and `Crucible.Assets` copies it to
    `shaders/slag.slang` beside the editor's library, so a game shader's
    `import slag;` finds it as the engine's do.
  - The compiler gains a third format, `ShaderBinaryFormat::Metallib`
    (2, Slag's `ShaderFormat::Metallib`): Slang's Metal target, only when
    asked, as DXIL is; on macOS, `xcrun -sdk macosx metal -std=metal4.0`
    makes the metallib, as Slag's own build does, and `MetalLibrary.cpp`
    puts Slag's `.slagmetal` header (`SLAGMETAL 1`, a compute entry's
    thread group size) in front. Elsewhere asking for it fails, saying
    why. `metallib` is the format's name in `CRUCIBLE_SHADER_FORMATS`
    (the default on macOS), shaderfax's `--formats`, and the importer's
    formats (macOS's).
  - Checked without a Mac: the suites on Linux (Vulkan) and Windows
    (D3D12, Vulkan), whose output Slag's accessors leave unchanged; a
    test compiling every engine shader and the test materials to Slang's
    Metal source (`metalSourceOnly`) and refusing the casts Apple's
    compiler rejects; the macOS branch of `MetalLibrary.cpp` compiled on
    Linux by hand (`posix_spawn` and `mkdtemp` are POSIX). Not checked:
    Apple's compiler accepting the source, and a metallib loading.
- **2026-12-18, step 2, the build.**
  - CMake: on macOS everything builds for arm64 with macOS 26 as the
    deployment target, set before `project()` so the dependencies get
    them too; an Intel target stops the configure. Slag's own defaults
    turn on Metal and leave Vulkan off. Slang comes from its
    `macos-aarch64` archive, pinned to the hash Slag's CI uses.
  - .NET: the runtime identifier `osx-arm64`. NativeAOT links libc++ and
    the frameworks SDL links on macOS plus Slag's (Metal, QuartzCore,
    Foundation), for test executables and for games' executables (the
    toolkit's `AotSystemLibraries`).
  - Libraries: CMake names shared libraries `.dylib`, so the core and
    importers resolvers, the editor's module extension, the launcher's
    module search and the plugin tests look for that; the launcher finds
    its folder through `@loader_path` and its own path through
    `_NSGetExecutablePath`; tests find the core through
    `DYLD_LIBRARY_PATH`. The CPU check is x64 only already.
  - File locations follow macOS's convention, `~/Library/Application
    Support/<Game>` for player data (SDL's preferences folder is there
    too) and `.../Crucible/Editor` for an installed editor, both kept
    by the owner (2026-12-18). Installing the editor
    stops with a message on macOS until packaging (step 5) makes it an
    app bundle.
  - Checked without a Mac: the suites on Linux and Windows; the
    launcher's macOS branch compiled on Linux against a stand-in for
    `mach-o/dyld.h`. Not checked: any CMake configure on macOS, the
    Slang archive's layout (`lib/cmake/slang`, assumed as on Linux), the
    framework list, and linking. Left for later steps: the editor's own
    game builds on a Mac (`--start-group`, `objcopy`) in step 4.
- **2026-12-18, step 3, the core's platform code.**
  - Windows are made with `SDL_WINDOW_METAL`. The first time the
    renderer asks for one's native window, SDL's Metal view is made and
    kept in the window's SDL properties (`crucible.metal_view`), and
    Slag gets its `CAMetalLayer` (`WindowKind::MetalLayer`).
    `destroyWindow` destroys the view first, as SDL asks.
  - Metal is a backend: `GraphicsBackend.Metal` in C# and the core, and
    `--backend metal` on the launchers (both kept by the owner,
    2026-12-18). It has no other backend to fall back to, so ADR
    0172's chain goes from the GPU asked for to Slag's first, then a
    software GPU. `Graphics.Restart` with no backend and no device uses
    it on macOS.
  - Crash reports use the signal handler, as on Linux. macOS turns a
    hardware fault's Mach exception into a signal when no exception port
    takes it, and .NET's port passes on faults outside managed code, so
    Crucible has no Mach handler of its own (the step list above named
    one before this was looked at). Without `/proc`, modules come from
    dyld's image list (offsets from the image's header, as `atos -l`
    takes them), readable memory from `vm_region_64`, registers from
    Darwin's `ucontext`, and the thread from `pthread_threadid_np`.
  - Memory, jobs, logging, module loading, and archives needed nothing:
    their POSIX paths are macOS's too, and jobs already named threads
    the macOS way.
  - Checked without a Mac: the suites on Linux and Windows; the crash
    handler's macOS code compiled on Linux against stand-ins for the
    Mach headers. Not checked: SDL's Metal view with Slag's swapchain,
    and a crash report on macOS.

- **2026-12-18, step 4, the editor.**
  - `PackagePlatform.MacOS` ("MacOS" in the editor too, `Build/MacOS/`
    for its packages), settled by the owner. The editor packages for the
    platform it runs on with `osx-arm64` on macOS.
  - Remote builds: a machine for each other platform (the owner's
    choice, over keeping one Other Machine), so a Linux editor builds
    Windows and macOS packages in one Build. `EditorSettings.RemoteMachines`
    holds them by platform; Build Settings shows a card for each other
    platform ticked ("Windows Machine", "MacOS Machine", "Linux Machine",
    kept by the owner with `RemoteMachines`), and Check Connection also says when a machine is of
    another platform. Settings from before keep their one machine as the
    other of Linux and Windows. The platform toggles stack, as three
    don't fit side by side. A Mac is reached over SSH (Remote Login);
    its `tar` is bsdtar, which reads the pax archives sent.
  - The NativeAOT link: Apple's linker has no `--start-group` and needs
    none (it searches every library until nothing is left to resolve), so
    the group is Linux's; debug information goes to a `.dSYM` beside the
    executable (`xcrun dsymutil`, then `strip -S`) as Linux's goes to a
    `.debug` file. The Steamworks library is `osx/libsteam_api.dylib`.
  - The system: Open in Default App and Show in Folder use `open` and
    `open -R` (a kind no app claims opens in the default text editor, as
    Crucible's own kinds are text); the trash is `NSFileManager`'s, through
    the Objective-C runtime, so Finder's Put Back restores a project and
    nothing asks for permission, as scripting Finder would. File dialogs
    were SDL's already.
  - Checks: on macOS the start screen's Delete Project check cancels, as
    on Windows (the Trash is the user's own); the mods check moves the
    home folder, as macOS's player data is under it.
  - Checked without a Mac: the suites on Linux and Windows, including
    the remote check's three-platform cards and a new test for the
    settings. Not checked: anything on a Mac (the link, `dsymutil`, the
    trash, `open`), and a remote build to or from one.

- **2026-12-19, step 5, packaging.**
  - A macOS package is an app bundle in its package folder,
    `Build/MacOS/JIT/<Project Name>.app` (the name as typed, `/` and `:`
    replaced, what Finder and the Dock show), its executable keeping the
    other platforms' sanitized name. Everything that sits beside the
    executable on Windows and Linux (the core, `Data/`, Steam's library
    and `steam_appid.txt`) is in `Contents/MacOS`, as .NET apps are
    bundled, so the launcher finds `Data/` as before; `Contents/Resources`
    holds the icon and Steam Input's upload folder stays beside the
    bundle. The owner chose this over Apple's layout (`Frameworks/`,
    `Resources/Data`), which needed the launcher to look in a third place,
    and the project's name over the executable's for the bundle.
    `Project.PackageRoot` gives where a package's executable and Data are,
    and every check that opened `Data/` or ran an executable goes through
    it.
  - `Info.plist`: the executable, the name, the version (Build Settings'),
    `public.app-category.games`, macOS 26, and the bundle identifier, a
    new Build Settings field, **Bundle Identifier** (the owner's choice
    over deriving one always), shown while MacOS is a platform; empty, it's
    `com.example.<Executable>`.
  - The icon: `AppIcon.icns`, PNGs from 16 to 512 px (1024 px from a
    source that large), made by the editor from the game's image; a game
    without one gets `Crucible.icns`, which `scripts/make_icons.py` now
    writes from the 1024 px art and the build copies beside the launchers
    on macOS.
  - Signing: `codesign --force --sign -` on each Mach-O executable,
    library and loadable bundle in the bundle (object files aren't
    signed), then on the bundle, which seals the rest as resources. No
    hardened runtime: Developer ID, which needs it and the JIT's
    entitlements, comes later.
  - The editor: `cmake --install` makes `~/Applications/Crucible.app`
    (the owner's choice over `/Applications`, which needs `sudo`, and
    over Application Support, which Launchpad doesn't list); `--prefix`
    names the bundle and must end in `.app`. The install's layout is its
    `Contents/MacOS`, run paths rewritten with `install_name_tool`
    (`@loader_path` for ELF's `$ORIGIN`), then `Info.plist`
    (`com.crucible.Editor`, settled by the owner) and `Crucible.icns`,
    then the same ad-hoc signing. Its settings stay in SDL's preferences
    folder.
  - `package_game` and `install.editor` check the bundles on macOS (the
    files in `Contents/MacOS`, `Info.plist`, the icon, `codesign --verify
    --deep --strict`, player data under `HOME`).
  - Checked without a Mac: the suites on Linux and Windows, and unit tests
    for the bundle's name and paths, bundle identifiers, `Info.plist`,
    ICNS files and which files are code. Not checked: `codesign`,
    `otool` and `install_name_tool` runs, a bundle opening in Finder, and
    whether code signed in `Contents/MacOS` beside data passes
    `codesign --verify --strict` (.NET apps bundled this way do).

- **2026-12-22, step 6, CI.**
  - The workflow "macOS" (`.github/workflows/macos.yml`), its own so that
    starting it never starts ci.yml's Linux and Windows jobs, both the
    owner's choice. By hand only, on `macos-26`, debug and release: the
    build, then the tests not labelled `gpu`. After the release build,
    also the owner's choice, packaging: the shipping build, `cmake
    --install` to its default place, the installed editor started with
    `--no-gpu`, and the Walker packaged by it as JIT and NativeAOT, each
    bundle's `Info.plist` and signature checked. The packages aren't run:
    a game needs Metal 4. The builds go on past errors and the logs are
    kept, so one run says as much as it can.
  - Found by reading for it, before any run:
    - NuGet restores in locked mode on GitHub, and `osx-arm64` was in no
      lock file: added to `RuntimeIdentifiers`, the lock files regenerated.
    - The binding generator: `/usr/bin/clang` has no libclang beside it, so
      CMake asks `xcrun` for the real one, and libclang is told the SDK.
    - NativeAOT's link inputs left out the frameworks .NET needs on macOS
      and its Swift libraries' folder.
    - The editor's own AOT link passed `-framework Cocoa` as two items,
      the second of which CMake takes for a library; and it built for the
      Mac's own macOS version, not 26.0.
  - Found by the first run that got a machine (the release job; GitHub was
    short of Macs, and the others waited 15 minutes and gave up): Slang's
    Metal output for `Texture2DMS.Load`, in three engine shaders
    (docs/open-items.md).
  - Found by the second run (release; the build and the shipping build
    passed, 490 of 517 tests did, and the install stopped):
    - 21 tests that create a device weren't labelled `gpu`, so
      `ctest -LE gpu` ran them. They are now.
    - Windows were always created with `SDL_WINDOW_METAL`, which SDL's
      offscreen driver refuses: only Cocoa's are now.
    - A shader's imported modules weren't its dependencies when the project
      was under a linked folder (as macOS's temporary folder is), because
      Slang reports files with links followed: changing one didn't
      reimport the shader. True on Linux too. `Project.AssetPathOf` now
      follows links as well.
    - `install_name_tool` refuses to delete and add the same run path: the
      install keeps one that's already there.
    - NativeAOT code targeted macOS 12, .NET's default, with a linker
      warning for each of the core's objects: `AppleMinOSVersion` is 26.0.
    - A shader test expected SPIR-V outside Windows.
  - Found by the third run (debug passed; in release all 496 tests passed,
    and signing the installed editor failed): `codesign` takes every file in
    `Contents/MacOS` for code and refuses the bundle while one, like
    `Crucible.Engine.runtimeconfig.json`, isn't signed. Step 5's layout
    can't work without signing data files, whose signatures are extended
    attributes that a remote build's `tar`, and many zip tools, drop.
    - The owner's choice: only the executable in `Contents/MacOS`, the rest
      still flat, in `Contents/Resources`. Over Apple's full layout
      (libraries in `Frameworks`), which spreads the files over three
      places, and over signing every file. The launcher and the engine look
      in one place still (`filesDirectory`, `ApplicationFolder`): beside
      the executable, or in a bundle `Contents/Resources`.
    - Apple prefers libraries in `Frameworks`. Ones in `Resources` are
      signed before the bundle; whether `codesign --verify --deep --strict`
      accepts them is for the next run, and notarization for Developer ID.
    - Found while changing it: the Steam plugin looked for `libsteam_api.so`
      on macOS, not the `libsteam_api.dylib` that Build copies.
  - The fourth run (release): the installed editor's bundle signs, verifies
    with `--deep --strict`, and starts, so libraries in `Resources` are
    accepted; the NativeAOT package builds and verifies. Open: signing the
    JIT package fails, its reason cut off in the log by `codesign`'s notes,
    which are left out now.
    - Its log showed shaders failing to import on every platform:
      `--no-gpu` builds (remote ones too, ADR 0146) never said where the
      shader library is, so plugins' shaders didn't compile with an empty
      Cache. Said now; the remote check and the workflow fail on it.

## Consequences

- CLAUDE.md's "No platforms beyond Slag's" and ADR 0008 now include
  macOS on Apple silicon.
- Until a Mac run, macOS support is written, not working: the manual and
  README say so.
- Material shaders with array parameters stop importing on every
  platform; none of the samples had any.
- Each macOS change is a third case in code that had two; parity tests
  that run on Windows and Linux run on macOS by hand until there's a
  Mac to run them on.
