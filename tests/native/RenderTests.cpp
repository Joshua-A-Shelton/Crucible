// Renderer foundation tests (ADR 0003, 0015). The "gpu" suite needs a device
// Slag supports and becomes a CTest label (tests/native/CMakeLists.txt), so
// machines without one can run `ctest -LE gpu`. Windows and presenting are
// checked by hand: the offscreen video driver has no window Slag can present
// to.

#include "TestModels.h" // pbrNeutral, srgbByte

#include <crucible/Render.h>

#include <SDL3/SDL.h>
#include <doctest/doctest.h>
#include <slag/Instance.h>
#include <slag/Swapchain.h>

#include <algorithm>
#include <array>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

using namespace crucible;
using slag::PresentMode;

TEST_CASE("Mailbox is chosen with three images when the window supports it")
{
    const std::array modes = {PresentMode::Fifo, PresentMode::Immediate, PresentMode::Mailbox};
    const render::PresentChoice choice = render::choosePresentMode(modes);
    CHECK(choice.mode == PresentMode::Mailbox);
    CHECK(choice.minImageCount == 3);
}

TEST_CASE("Without Mailbox Fifo is chosen with two images and never Immediate")
{
    const std::array modes = {PresentMode::Fifo, PresentMode::Immediate};
    const render::PresentChoice choice = render::choosePresentMode(modes);
    CHECK(choice.mode == PresentMode::Fifo);
    CHECK(choice.minImageCount == 2);
    CHECK(render::choosePresentMode({}).mode == PresentMode::Fifo);
}

TEST_CASE("A present mode preference applies only where the window supports it")
{
    const std::array both = {PresentMode::Fifo, PresentMode::Mailbox};
    const std::array fifoOnly = {PresentMode::Fifo};
    CHECK(render::choosePresentMode(both, render::PresentPreference::Fifo).mode == PresentMode::Fifo);
    CHECK(render::choosePresentMode(both, render::PresentPreference::Fifo).minImageCount == 2);
    CHECK(render::choosePresentMode(both, render::PresentPreference::Mailbox).mode == PresentMode::Mailbox);
    CHECK(render::choosePresentMode(fifoOnly, render::PresentPreference::Mailbox).mode == PresentMode::Fifo);
}

TEST_CASE("Surfaces need the renderer and unknown surfaces are reported")
{
    CHECK(render::createSurface(platform::WindowHandle{1}).status() == Status::Unsupported);
    CHECK(render::waitForNextFrame(render::SurfaceHandle{}).status() == Status::NotFound);
    CHECK(render::renderFrame(render::SurfaceHandle{3}, nullptr, 0, 0, 0, 0, 1).status() == Status::NotFound);
    render::destroySurface(render::SurfaceHandle{3}); // ignored
    CHECK(render::setGpuTiming(render::SurfaceHandle{1}, true).status() == Status::NotFound);
    CHECK(render::gpuFrameDoneNs(render::SurfaceHandle{1}, 1) == 0);
    CHECK(render::framesSubmitted(render::SurfaceHandle{1}) == 0);
    CHECK_FALSE(render::pacingWaitsForPresent());
}

TEST_CASE("A GPU ID is a vendor and device in hexadecimal")
{
    uint32_t vendor = 0;
    uint32_t device = 0;
    CHECK(render::parseGpuId("10de:1f07", vendor, device));
    CHECK(vendor == 0x10de);
    CHECK(device == 0x1f07);
    CHECK(render::parseGpuId("1002:744C", vendor, device));
    CHECK(device == 0x744c);
    for (const char* bad : {"", "10de", ":1f07", "10de:", "10de:xyz", "NVIDIA GeForce RTX 2070", "123456789:1"})
    {
        CAPTURE(bad);
        CHECK_FALSE(render::parseGpuId(bad, vendor, device));
    }
}

TEST_CASE("Without a renderer no GPU is running or listed")
{
    CHECK(render::runningGpu().status() == Status::NotFound);
    CHECK(render::listedGpus({}) == 0);
    CHECK(render::gpuName(0, {}) == 0);
    CHECK(render::graphicsFallback() == render::GraphicsFallback::None);
}

namespace {

// CRUCIBLE_TEST_FAIL_GPUS while alive: every hardware GPU fails to start.
struct FailingHardware
{
    FailingHardware()
    {
#if defined(_WIN32)
        _putenv_s("CRUCIBLE_TEST_FAIL_GPUS", "1");
#else
        setenv("CRUCIBLE_TEST_FAIL_GPUS", "1", 1);
#endif
    }
    ~FailingHardware()
    {
#if defined(_WIN32)
        _putenv_s("CRUCIBLE_TEST_FAIL_GPUS", "");
#else
        unsetenv("CRUCIBLE_TEST_FAIL_GPUS");
#endif
    }
};

std::string nameOf(uint32_t index)
{
    std::string name(256, '\0');
    name.resize(render::gpuName(index, {reinterpret_cast<uint8_t*>(name.data()), name.size()}));
    return name;
}

} // namespace

TEST_SUITE("gpu")
{
    TEST_CASE("The GPU asked for runs and one not listed falls back to the first")
    {
        const slag::Backend backend = slag::InstanceDesc{}.backend;
        // Only where a hardware GPU starts: hosted CI's WARP is the end of
        // the chain, not Slag's first (the next test covers it).
        REQUIRE(render::initialize(backend));
        const bool hardware = render::graphicsFallback() == render::GraphicsFallback::None;
        render::shutdown();
        if (!hardware)
        {
            MESSAGE("no hardware GPU starts here");
            return;
        }
        REQUIRE(render::initialize(render::GpuRequest{.backend = backend, .gpu = "ffff:ffff"}));
        CHECK(render::graphicsFallback() == render::GraphicsFallback::GpuMissing);
        Result<render::GpuInfo> running = render::runningGpu();
        REQUIRE(running);
        std::vector<render::GpuInfo> listed(render::listedGpus({}));
        REQUIRE(!listed.empty());
        CHECK(render::listedGpus(listed) == listed.size());
        CHECK(running.value().index == 0); // Slag's first
        const render::GpuInfo first = listed[0];
        const std::string name = nameOf(first.index);
        CHECK(!name.empty());
        render::shutdown();

        // By its ID, and by its name: no fallback.
        char id[32];
        std::snprintf(id, sizeof(id), "%x:%x", first.vendorId, first.deviceId);
        for (const std::string& asked : {std::string(id), name})
        {
            CAPTURE(asked);
            REQUIRE(render::initialize(render::GpuRequest{.backend = backend, .gpu = asked}));
            CHECK(render::graphicsFallback() == render::GraphicsFallback::None);
            REQUIRE(render::runningGpu());
            CHECK(render::runningGpu().value().vendorId == first.vendorId);
            CHECK(render::runningGpu().value().deviceId == first.deviceId);
            render::shutdown();
        }
        CHECK(render::runningGpu().status() == Status::NotFound);
    }

    TEST_CASE("With no hardware GPU starting the chain ends at software or fails")
    {
        const FailingHardware failing;
        const slag::Backend backend = slag::InstanceDesc{}.backend;
        // The exact form stays on its backend, taking its software GPU.
        Result<void> exact = render::initialize(backend);
#if defined(_WIN32)
        REQUIRE(exact);
        CHECK(render::graphicsFallback() == render::GraphicsFallback::Software);
        render::shutdown();
#else
        CHECK(exact.status() == Status::Unsupported);
#endif
        Result<void> started = render::initialize(render::GpuRequest{.backend = backend, .gpu = {}});
#if defined(_WIN32)
        // WARP, through D3D12.
        REQUIRE(started);
        CHECK(render::graphicsFallback() == render::GraphicsFallback::Software);
        REQUIRE(render::runningGpu());
        CHECK(render::runningGpu().value().type == render::GpuType::Software);
        CHECK(render::runningGpu().value().backend == render::GraphicsBackend::D3D12);
        render::shutdown();
#else
        // No software GPU meets Slag's baseline on Linux (lavapipe lacks
        // descriptor heaps).
        CHECK(started.status() == Status::Unsupported);
        CHECK(render::graphicsFallback() == render::GraphicsFallback::None);
#endif
        CHECK(render::runningGpu().status() == Status::NotFound);
    }

    TEST_CASE("The renderer starts and stops on the default backend")
    {
        REQUIRE(platform::initialize());
        REQUIRE(render::initialize(slag::InstanceDesc{}.backend));

        // The offscreen driver's windows have no native handle to present to.
        crucible::Result<platform::WindowHandle> window = platform::createWindow(64, 64, "render test");
        REQUIRE(window);
        CHECK(render::createSurface(window.value()).status() == Status::Unsupported);
        platform::destroyWindow(window.value());

        render::shutdown();
        platform::shutdown();

        // Shutting down twice is harmless, and the renderer can start again.
        render::shutdown();
        REQUIRE(render::initialize(slag::InstanceDesc{}.backend));
        render::shutdown();
    }
}

namespace {

// Every backend compiled in; a backend with no supported device is skipped
// with a message (Vulkan without VK_EXT_descriptor_heap, for example).
std::vector<slag::Backend> compiledBackends()
{
    std::vector<slag::Backend> backends;
    for (slag::Backend backend : {slag::Backend::D3D12, slag::Backend::Vulkan})
    {
        if (slag::isBackendAvailable(backend))
        {
            backends.push_back(backend);
        }
    }
    return backends;
}

const char* backendName(slag::Backend backend)
{
    return backend == slag::Backend::D3D12 ? "D3D12" : "Vulkan";
}

// One pixel, B8G8R8A8 as read back.
struct Bgra
{
    uint8_t b, g, r, a;
};

bool near(Bgra pixel, Bgra expected)
{
    auto close = [](uint8_t value, uint8_t want) {
        return value + 1 >= want && value <= want + 1;
    };
    return close(pixel.b, expected.b) && close(pixel.g, expected.g) && close(pixel.r, expected.r) &&
           close(pixel.a, expected.a);
}

Bgra pixelAt(const std::vector<uint8_t>& pixels, uint32_t width, uint32_t x, uint32_t y)
{
    const size_t at = (size_t{y} * width + x) * 4;
    return {pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]};
}

// The default render steps' frame without meshes (ADR 0048, 0051, 0055): the
// clear color, tonemapped, everywhere (within one step: hardware may round
// the sRGB encoding either way), resolved from the MSAA scene color. Alpha is
// always 255: the backbuffer's alpha means nothing to a window.
void checkFrame(const std::vector<uint8_t>& pixels, uint32_t width, uint32_t height, Bgra clear)
{
    uint32_t wrong = 0;
    for (uint32_t y = 0; y < height; ++y)
    {
        for (uint32_t x = 0; x < width; ++x)
        {
            wrong += near(pixelAt(pixels, width, x, y), clear) ? 0 : 1;
        }
    }
    CHECK(wrong == 0);
}

} // namespace

TEST_SUITE("gpu")
{
    TEST_CASE("Offscreen frames render the steps and read back sRGB-encoded on every backend")
    {
        REQUIRE(platform::initialize());
        for (slag::Backend backend : compiledBackends())
        {
            CAPTURE(backendName(backend));
            if (!render::initialize(backend))
            {
                MESSAGE("no supported device for " << backendName(backend) << "; skipped");
                continue;
            }

            constexpr uint32_t width = 64;
            constexpr uint32_t height = 32;
            crucible::Result<render::SurfaceHandle> surface = render::createOffscreenSurface(width, height);
            REQUIRE(surface);
            std::vector<uint8_t> pixels(width * height * 4);
            CHECK(render::readSurfacePixels(surface.value(), pixels).status() == Status::NotFound); // no frame yet

            // Tonemapped (PBR Neutral), then sRGB-encoded; alpha isn't
            // encoded.
            REQUIRE(render::renderFrame(surface.value(), nullptr, 0, 1.0f, 0.0f, 0.5f, 1.0f));
            REQUIRE(render::readSurfacePixels(surface.value(), pixels));
            const Vector3 first = test::pbrNeutral({1, 0, 0.5f});
            checkFrame(pixels, width, height,
                       {test::srgbByte(first.z), test::srgbByte(first.y), test::srgbByte(first.x), 255});

            // A later frame replaces it, through both frames in flight, paced.
            REQUIRE(render::setGpuTiming(surface.value(), true));
            for (int frame = 0; frame < 5; ++frame)
            {
                REQUIRE(render::waitForNextFrame(surface.value()));
                REQUIRE(render::renderFrame(surface.value(), nullptr, 0, 0.0f, 1.0f, 0.0f, 0.25f));
            }
            REQUIRE(render::readSurfacePixels(surface.value(), pixels));
            const Vector3 second = test::pbrNeutral({0, 1, 0});
            checkFrame(pixels, width, height,
                       {test::srgbByte(second.z), test::srgbByte(second.y), test::srgbByte(second.x), 255});
            CHECK(render::framesSubmitted(surface.value()) == 6);
            // The GPU timing thread stamps finished frames on its own
            // schedule, so a loaded machine may need a moment.
            uint64_t done = 0;
            for (int attempt = 0; attempt < 200 && done == 0; ++attempt)
            {
                done = render::gpuFrameDoneNs(surface.value(), 6);
                if (done == 0)
                {
                    SDL_Delay(10);
                }
            }
            CHECK(done != 0);

            std::vector<uint8_t> tooSmall(16);
            CHECK(render::readSurfacePixels(surface.value(), tooSmall).status() == Status::InvalidData);

            render::destroySurface(surface.value());
            CHECK(render::readSurfacePixels(surface.value(), pixels).status() == Status::NotFound);
            render::shutdown();
        }
        platform::shutdown();
    }
}

// By hand, on a desktop (skipped otherwise; needs a real video driver):
//     crucible_native_tests --no-skip --test-suite=window
// Clears a real window through a color cycle, resizes it halfway through, and
// prints the present mode and frame times.
TEST_SUITE("window" * doctest::skip())
{
    TEST_CASE("A window clears and presents through a resize")
    {
        REQUIRE(platform::initialize());
        REQUIRE(render::initialize(slag::InstanceDesc{}.backend));
        crucible::Result<platform::WindowHandle> window = platform::createWindow(640, 360, "Crucible render test");
        REQUIRE(window);
        crucible::Result<render::SurfaceHandle> surface = render::createSurface(window.value());
        REQUIRE(surface);

        const uint32_t firstWidth = platform::windowPixelSize(window.value()).width;
        constexpr uint32_t frames = 240;
        std::array<platform::InputEvent, 64> events;
        uint64_t start = platform::timestampNow();
        uint64_t longest = 0;
        for (uint32_t frame = 0; frame < frames; ++frame)
        {
            const uint64_t frameStart = platform::timestampNow();
            REQUIRE(render::waitForNextFrame(surface.value()));
            (void)platform::pollEvents(events);
            if (frame == frames / 2)
            {
                SDL_SetWindowSize(SDL_GetWindowFromID(window.value().value), 800, 450);
            }
            const float t = static_cast<float>(frame) / frames;
            REQUIRE(render::renderFrame(surface.value(), nullptr, 0, t, 0.2f, 1.0f - t, 1.0f));
            longest = std::max(longest, platform::timestampNow() - frameStart);
        }
        const double seconds = static_cast<double>(platform::timestampNow() - start) / 1e9;
        MESSAGE(frames << " frames in " << seconds << " s (" << frames / seconds << " fps), longest frame "
                       << static_cast<double>(longest) / 1e6 << " ms");
        // Pixel sizes scale with the display, so only check that it changed.
        CHECK(platform::windowPixelSize(window.value()).width != firstWidth);

        render::destroySurface(surface.value());
        platform::destroyWindow(window.value());
        render::shutdown();
        platform::shutdown();
    }
}
