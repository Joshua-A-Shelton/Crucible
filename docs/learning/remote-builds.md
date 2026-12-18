# Remote builds

How Crucible builds a game's package for the other operating system, by
asking another machine to (ADR 0146).

## Why not cross-compile?

A package holds compiled code for one OS: the game's C#, Crucible's C++,
and maybe the game's own C++. .NET can publish ordinary C# for another
OS, but NativeAOT (compiling C# to a native executable) can't: it links
with that OS's toolchain. C++ is the same. So the dependable way to build
for Windows is on Windows, and for Linux on Linux. A virtual machine, WSL
on Windows, or a second PC all count.

## Asking another machine

The editor reaches the other machine with the same `ssh` the developer
uses in a terminal, and their own keys: it never sees a password. Every
step is a command run there:

1. Ask the Crucible there which build it is.
2. Send the project.
3. Run Build there.
4. Bring the package back.

Linux, Windows 10+, and macOS all ship `tar`, so files travel as one tar
stream through ssh, in any direction, without anything else installed.

## The same engine on both sides

Two packages of one game should come from one engine. A version number
isn't enough during development, when the engine changes between
versions; a git commit isn't either, since an edited working tree and a
copy without history build the same code. So each build hashes the
engine's own sources, normalizing line endings, and the two machines must
match.

## Sending only what changed

Projects are big; their imported Cache bigger. The other machine keeps
its own copy of the project, with its own Cache, between builds. Each
build hashes the project's files here, compares them with the list the
last send left there, and sends only the files that differ, plus the
names of files deleted since. The first build sends everything and
imports it all; after that a small change sends a few files.

## Building without a GPU

Crucible's editor normally starts the renderer before anything else, but
building a package needs none of it: importing, compiling, cooking, and
copying are all CPU work. So `--no-gpu` starts no renderer and runs no
frames; the editor builds and exits. That lets WSL, a server, or a
headless VM build packages even though none has a GPU Crucible could
render with.
