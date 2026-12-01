#pragma once

// Inside the platform layer: what Platform.cpp shares with its Wayland part
// (PlatformWayland.cpp, ADR 0066).

#include <crucible/Platform.h>

#include <SDL3/SDL.h>

#include <cstdint>
#include <span>

namespace crucible::platform {

// Window icons (WindowIcon.cpp, ADR 0140): the default read once while the
// platform starts, given to each window as it's made, and let go at the end;
// and an RGBA8 surface of pixels (null if it can't be made), the caller's to destroy.
void loadDefaultWindowIcon();
void applyDefaultWindowIcon(SDL_Window* window);
void freeDefaultWindowIcon();
SDL_Surface* iconSurface(std::span<const uint8_t> pixels, uint32_t width, uint32_t height);

// Queues a drag event (DragMoved, DragDropped, DragCanceled) for the next
// pollEvents, in order with SDL's own events. Positions are pixels in the
// window (0 for none of ours).
void pushDragEvent(InputEventType type, SDL_WindowID window, float x, float y);

#if defined(CRUCIBLE_PLATFORM_WAYLAND)
namespace wayland {

// A connection of Crucible's own beside SDL's on SDL's display, for window
// drags SDL doesn't offer: it starts when SDL runs on Wayland, and does
// nothing otherwise (libwayland-client is loaded at run time).
void start();
void stop();
bool running();
WindowDragSupport dragSupport();
// From the source window's last press; `dragged` (or null) is attached so
// the compositor moves it, `offsetX`/`offsetY` (window coordinates) under the
// pointer. False if the drag couldn't start.
bool startDrag(SDL_Window* source, SDL_Window* dragged, float offsetX, float offsetY);
// A move by the compositor (xdg_toplevel.move) from the window's last press.
bool startMove(SDL_Window* window);
void stopDrag();
// Reads Crucible's queue after SDL has read the socket, turning drag events
// into pushDragEvent calls.
void dispatch();

} // namespace wayland
#endif

#if defined(CRUCIBLE_PLATFORM_X11)
// A move by the window manager (_NET_WM_MOVERESIZE, libX11 loaded at run
// time), from the pointer's place on the root window.
namespace x11 {
bool startMove(SDL_Window* window, float rootX, float rootY);
}
#endif

#if defined(_WIN32)
// A move by Windows, as from the caption (WM_NCLBUTTONDOWN).
namespace windows {
bool startMove(SDL_Window* window);
}
#endif

} // namespace crucible::platform
