// Crash reports (ADR 0178): the folder keeps the newest reports, and the last
// run's is told once. (Crashing itself is checked by the launcher's crash
// tests: a test can't crash and pass.) doctest_discover_tests runs each case
// in its own process, so installing the handlers here touches no other test.

#include <crucible/Crash.h>

#include <doctest/doctest.h>

#include <filesystem>
#include <fstream>
#include <string>

using namespace crucible;

namespace {

void write(const std::filesystem::path& path, const std::string& text)
{
    std::ofstream(path, std::ios::binary) << text;
}

} // namespace

TEST_CASE("A crash folder keeps the newest reports and tells the last run's once")
{
    std::error_code error;
    const std::filesystem::path folder = std::filesystem::temp_directory_path(error) / "crucible-crash-test";
    std::filesystem::remove_all(folder, error);
    REQUIRE(std::filesystem::create_directories(folder, error));
    for (uint32_t i = 1; i <= crash::keptReports + 2; ++i)
    {
        const std::string name = "crash-2026-12-0" + std::to_string(i) + "-120000";
        write(folder / (name + ".txt"), "Crucible crash report\n");
        write(folder / (name + ".dmp"), "MDMP");
    }
    write(folder / "notes.txt", "not a report");
    const std::filesystem::path newest = folder / "crash-2026-12-07-120000.txt";
    const std::u8string newestUtf8 = newest.u8string();
    write(folder / "last-crash", std::string(newestUtf8.begin(), newestUtf8.end()));

    const std::u8string utf8 = folder.u8string();
    REQUIRE(crash::install({reinterpret_cast<const char*>(utf8.data()), utf8.size()}, "Crash test"));
    CHECK_FALSE(crash::install({}, "again"));
    CHECK(crash::folder() == std::string_view(reinterpret_cast<const char*>(utf8.data()), utf8.size()));
    CHECK(crash::lastRunCrash() ==
          std::string_view(reinterpret_cast<const char*>(newestUtf8.data()), newestUtf8.size()));
    CHECK_FALSE(std::filesystem::exists(folder / "last-crash"));

    // The two oldest went, with their minidumps; other files stay.
    CHECK_FALSE(std::filesystem::exists(folder / "crash-2026-12-01-120000.txt"));
    CHECK_FALSE(std::filesystem::exists(folder / "crash-2026-12-02-120000.dmp"));
    for (uint32_t i = 3; i <= crash::keptReports + 2; ++i)
    {
        const std::string name = "crash-2026-12-0" + std::to_string(i) + "-120000";
        CHECK(std::filesystem::exists(folder / (name + ".txt")));
        CHECK(std::filesystem::exists(folder / (name + ".dmp")));
    }
    CHECK(std::filesystem::exists(folder / "notes.txt"));
    std::filesystem::remove_all(folder, error);
}
