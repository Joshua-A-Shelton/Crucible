# Icons

Where an application's icon lives on each system, what an ICO file is, and
how Crucible gives the editor and its games theirs (ADR 0140).

## Three places, not one

An icon shows in three places, and each system finds it differently:

- **The window** (its title bar, the taskbar, Alt+Tab). The program sets it
  itself, from pixels, after making the window. Crucible reads a PNG beside
  the executable and gives it to every window.
- **The file** (Explorer, a shortcut). On Windows the icon is *inside* the
  executable, as a resource. Linux executables have none.
- **The desktop's menu.** On Linux a small text file, a desktop entry
  (`.desktop`), names the program, how to run it, and its icon's file.
  Desktops read these for their menus and match them to windows by class
  (`StartupWMClass`).

## An ICO is several pictures

An icon is drawn at many sizes: 16 px in a title bar, 256 px in a big
folder view. Shrinking one big picture to 16 px loses its shape. So an ICO
file holds one picture per size, and the system picks the closest.
Modern Windows lets each be a PNG. Crucible's small sizes are cut closer
to the crucible, so its glow doesn't eat them.

## Shrinking with transparency

Averaging pixels to shrink a picture goes wrong at transparent edges. A
transparent pixel still has a colour (often black), and plain averaging
mixes it in, leaving a dark rim. The fix is to weight each colour by its
alpha first (premultiply), average, then divide back out. Transparent
pixels then add nothing to the colour, only to the transparency.

## Writing into an executable

A package's executable is the engine's launcher, copied (or linked) and
renamed. Its icon resource is replaced afterwards, through Windows' own
calls for this (`BeginUpdateResource`, `UpdateResource`,
`EndUpdateResource`): one resource per picture, and a group listing them.
The launcher's own icon uses the same IDs, so the game's takes its place.

## Removing a painted background

Image tools show transparency as a grey checkerboard. Some exports paint
that checkerboard into the image. To take it out again, notice that the
squares are grey (red, green, and blue equal) and the glow is warm:

- over any grey, how far red exceeds blue grows with the glow's opacity;
- so that excess gives the opacity, whatever grey was behind;
- the glow's own colour is then worked back out.

The solid crucible is kept whole inside its dark outline.

## Try it

1. Build the editor: its window, taskbar entry, and (on Windows) its file
   show the crucible.
2. In Build Settings, pick one of the project's images as the Icon and
   build. The package's window, its executable (Windows), and its desktop
   entry (Linux) show the image.
3. On Linux, copy the package's `.desktop` file into
   `~/.local/share/applications`: the game is in the desktop's menu.
