#pragma once

// The log, as the crash handler reads it (ADR 0178): no locks and no
// allocation, so a crash inside the log itself doesn't hang the report. Best
// effort: a message being written as the crash happens may come out torn.

#include <cstddef>
#include <cstdint>
#include <string_view>

namespace crucible::log {

// The last messages written (at most 32), oldest first.
uint32_t recentCount();
std::string_view recent(uint32_t index);

// Appends to the log file, if one is open, bypassing its buffer and lock.
void writeToFileRaw(const char* text, size_t length);

} // namespace crucible::log
