#include "MetalLibrary.h"

#include "Common.h"

#include <cstdio>
#include <cstring>

#if defined(__APPLE__)
#include <fcntl.h>
#include <spawn.h>
#include <sys/wait.h>
#include <unistd.h>

#include <cstdlib>

extern char** environ;
#endif

namespace crucible::importers {

namespace {

void appendBytes(Vector<uint8_t>& out, const void* bytes, size_t size)
{
    const size_t at = out.size();
    out.resize(at + size);
    std::memcpy(out.data() + at, bytes, size);
}

#if defined(__APPLE__)

// The whole of a small file; false if it can't be read.
bool readFile(const char* path, Vector<uint8_t>& out)
{
    FILE* file = std::fopen(path, "rb");
    if (file == nullptr)
    {
        return false;
    }
    char buffer[65536];
    size_t read;
    while ((read = std::fread(buffer, 1, sizeof(buffer), file)) > 0)
    {
        appendBytes(out, buffer, read);
    }
    std::fclose(file);
    return true;
}

bool writeFile(const char* path, std::string_view text)
{
    FILE* file = std::fopen(path, "wb");
    if (file == nullptr)
    {
        return false;
    }
    const bool written = std::fwrite(text.data(), 1, text.size(), file) == text.size();
    return std::fclose(file) == 0 && written;
}

// A folder of its own under the temporary folder, removed with what's in it.
struct TemporaryFolder
{
    char path[1024] = {};
    bool made = false;

    TemporaryFolder()
    {
        const char* root = std::getenv("TMPDIR");
        std::snprintf(path, sizeof(path), "%s/crucible-metal-XXXXXX", root != nullptr && *root ? root : "/tmp");
        made = mkdtemp(path) != nullptr;
    }
    ~TemporaryFolder()
    {
        if (made)
        {
            for (const char* name : {"shader.metal", "shader.metallib", "errors.txt"})
            {
                char file[1100];
                std::snprintf(file, sizeof(file), "%s/%s", path, name);
                std::remove(file);
            }
            rmdir(path);
        }
    }
};

#endif

} // namespace

void appendSlagMetalHeader(std::string_view entryName, const uint32_t* threadGroupSize, Vector<uint8_t>& out)
{
    constexpr std::string_view magic = "SLAGMETAL 1\n";
    appendBytes(out, magic.data(), magic.size());
    if (threadGroupSize != nullptr)
    {
        char line[64];
        appendBytes(out, entryName.data(), entryName.size());
        const int length = std::snprintf(line, sizeof(line), " %u %u %u\n", threadGroupSize[0], threadGroupSize[1],
                                         threadGroupSize[2]);
        appendBytes(out, line, static_cast<size_t>(length));
    }
    appendBytes(out, "\n", 1);
}

Status makeSlagMetal(std::string_view metalSource, std::string_view entryName, const uint32_t* threadGroupSize,
                     Vector<uint8_t>& out)
{
#if defined(__APPLE__)
    TemporaryFolder folder;
    if (!folder.made)
    {
        return fail("can't make a temporary folder for Apple's Metal compiler");
    }
    char source[1100];
    char library[1100];
    char errors[1100];
    std::snprintf(source, sizeof(source), "%s/shader.metal", folder.path);
    std::snprintf(library, sizeof(library), "%s/shader.metallib", folder.path);
    std::snprintf(errors, sizeof(errors), "%s/errors.txt", folder.path);
    if (!writeFile(source, metalSource))
    {
        return fail("can't write %s for Apple's Metal compiler", source);
    }

    // As Slag builds its own (Slag's cmake/SlagShaders.cmake): Metal 4,
    // through xcrun so the Xcode or command line tools' compiler is found.
    char xcrun[] = "xcrun";
    char sdk[] = "-sdk";
    char macosx[] = "macosx";
    char metal[] = "metal";
    char standard[] = "-std=metal4.0";
    char output[] = "-o";
    char* arguments[] = {xcrun, sdk, macosx, metal, standard, output, library, source, nullptr};
    posix_spawn_file_actions_t actions;
    posix_spawn_file_actions_init(&actions);
    posix_spawn_file_actions_addopen(&actions, STDOUT_FILENO, errors, O_WRONLY | O_CREAT | O_TRUNC, 0644);
    posix_spawn_file_actions_adddup2(&actions, STDOUT_FILENO, STDERR_FILENO);
    pid_t process = 0;
    const int spawned = posix_spawnp(&process, xcrun, &actions, nullptr, arguments, environ);
    posix_spawn_file_actions_destroy(&actions);
    if (spawned != 0)
    {
        return fail("can't run Apple's Metal compiler (xcrun): %s; install the Xcode command line tools",
                    std::strerror(spawned));
    }
    int result = 0;
    while (waitpid(process, &result, 0) < 0)
    {
    }
    if (!WIFEXITED(result) || WEXITSTATUS(result) != 0)
    {
        Vector<uint8_t> message(MemoryTag::Assets);
        readFile(errors, message);
        return fail("Apple's Metal compiler failed:\n%.*s", static_cast<int>(message.size()),
                    reinterpret_cast<const char*>(message.data()));
    }
    appendSlagMetalHeader(entryName, threadGroupSize, out);
    if (!readFile(library, out))
    {
        return fail("Apple's Metal compiler wrote no metallib");
    }
    return Status::Ok;
#else
    static_cast<void>(metalSource);
    static_cast<void>(entryName);
    static_cast<void>(threadGroupSize);
    static_cast<void>(out);
    return fail("metallibs can only be made on macOS, where Apple's Metal compiler runs (ADR 0181)");
#endif
}

} // namespace crucible::importers
