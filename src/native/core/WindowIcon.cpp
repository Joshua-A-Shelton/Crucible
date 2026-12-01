// Window icons (ADR 0140): every window's, as the system shows it (its
// title bar, the taskbar, the window switcher). The default is a PNG beside
// the executable, read once while the platform starts: a package's
// Data/Icon.png (its game's, written by the editor's packager), else
// Crucible.png (the editor's, and a game run from the engine's build).
// Decoded with stb_image (stb is already the engine's, ADR 0083), compiled
// here alone and static, so it can't clash with the importers' copy.

#include "PlatformInternal.h"

#include <crucible/Log.h>
#include <crucible/Memory.h>

#include <cstddef>
#include <cstdio>
#include <cstring>

namespace {

// stb's free gives no size and Crucible's needs one, so each block keeps it.
constexpr size_t prefix = 16;

void* iconAllocate(size_t size)
{
    auto* block = static_cast<std::byte*>(crucible::tryAllocate(size + prefix, 16, crucible::MemoryTag::Platform));
    if (block == nullptr)
    {
        return nullptr;
    }
    std::memcpy(block, &size, sizeof(size));
    return block + prefix;
}

void iconFree(void* pointer)
{
    if (pointer == nullptr)
    {
        return;
    }
    std::byte* block = static_cast<std::byte*>(pointer) - prefix;
    size_t size = 0;
    std::memcpy(&size, block, sizeof(size));
    crucible::free(block, size + prefix, crucible::MemoryTag::Platform);
}

void* iconReallocate(void* pointer, size_t size)
{
    void* grown = iconAllocate(size);
    if (grown != nullptr && pointer != nullptr)
    {
        size_t old = 0;
        std::memcpy(&old, static_cast<std::byte*>(pointer) - prefix, sizeof(old));
        std::memcpy(grown, pointer, old < size ? old : size);
        iconFree(pointer);
    }
    return grown;
}

} // namespace

#define STB_IMAGE_IMPLEMENTATION
#define STB_IMAGE_STATIC
#define STBI_ONLY_PNG
#define STBI_NO_STDIO
#define STBI_NO_LINEAR
#define STBI_NO_HDR
#define STBI_MALLOC(size) iconAllocate(size)
#define STBI_REALLOC(pointer, size) iconReallocate(pointer, size)
#define STBI_FREE(pointer) iconFree(pointer)
#if defined(__GNUC__)
#pragma GCC diagnostic push
#pragma GCC diagnostic ignored "-Wunused-function"
#pragma GCC diagnostic ignored "-Wmissing-field-initializers"
#pragma GCC diagnostic ignored "-Wsign-compare"
#pragma GCC diagnostic ignored "-Wimplicit-fallthrough"
#elif defined(_MSC_VER)
#pragma warning(push, 0)
#endif
#include <stb_image.h>
#if defined(__GNUC__)
#pragma GCC diagnostic pop
#elif defined(_MSC_VER)
#pragma warning(pop)
#endif

namespace crucible::platform {

namespace {

SDL_Surface* defaultIcon = nullptr;

} // namespace

SDL_Surface* iconSurface(std::span<const uint8_t> pixels, uint32_t width, uint32_t height)
{
    if (width == 0 || height == 0 || pixels.size() < size_t{width} * height * 4)
    {
        return nullptr;
    }
    SDL_Surface* borrowed =
        SDL_CreateSurfaceFrom(static_cast<int>(width), static_cast<int>(height), SDL_PIXELFORMAT_RGBA32,
                              const_cast<uint8_t*>(pixels.data()), static_cast<int>(width * 4));
    if (borrowed == nullptr)
    {
        return nullptr;
    }
    SDL_Surface* owned = SDL_DuplicateSurface(borrowed);
    SDL_DestroySurface(borrowed);
    return owned;
}

void loadDefaultWindowIcon()
{
    const char* base = SDL_GetBasePath();
    if (base == nullptr)
    {
        return;
    }
    for (const char* name : {"Data/Icon.png", "Crucible.png"})
    {
        char path[2048];
        if (std::snprintf(path, sizeof(path), "%s%s", base, name) >= static_cast<int>(sizeof(path)))
        {
            continue;
        }
        size_t size = 0;
        void* file = SDL_LoadFile(path, &size);
        if (file == nullptr)
        {
            continue;
        }
        int width = 0, height = 0, channels = 0;
        stbi_uc* pixels = stbi_load_from_memory(static_cast<const stbi_uc*>(file), static_cast<int>(size), &width,
                                                &height, &channels, 4);
        SDL_free(file);
        if (pixels == nullptr)
        {
            log::warning("the window icon %s can't be read", name);
            continue;
        }
        defaultIcon = iconSurface(std::span<const uint8_t>(pixels, size_t(width) * size_t(height) * 4),
                                  static_cast<uint32_t>(width), static_cast<uint32_t>(height));
        stbi_image_free(pixels);
        return;
    }
}

void applyDefaultWindowIcon(SDL_Window* window)
{
    if (defaultIcon != nullptr && window != nullptr)
    {
        SDL_SetWindowIcon(window, defaultIcon); // not every desktop lets a window set one
    }
}

void freeDefaultWindowIcon()
{
    if (defaultIcon != nullptr)
    {
        SDL_DestroySurface(defaultIcon);
        defaultIcon = nullptr;
    }
}

} // namespace crucible::platform
