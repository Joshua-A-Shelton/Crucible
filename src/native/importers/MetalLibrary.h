#pragma once

// Metal shader code (ADR 0181): Slang's Metal source compiled into a
// metallib by Apple's compiler, behind the header Slag's Metal backend reads
// (Slag ADR 0074, ".slagmetal"):
//
//   SLAGMETAL 1
//   <entry point> <x> <y> <z>     for a compute entry point
//   <empty line>
//   <metallib bytes>
//
// Metal takes a compute shader's thread group size at dispatch, and Slang's
// Metal output drops [numthreads], so the header carries it. Internal.

#include <crucible/Result.h>
#include <crucible/Vector.h>

#include <cstdint>
#include <string_view>

namespace crucible::importers {

// Apple's compiler runs only on macOS: elsewhere this fails, saying so.
// `threadGroupSize` is null for vertex and pixel entry points.
Status makeSlagMetal(std::string_view metalSource, std::string_view entryName, const uint32_t* threadGroupSize,
                     Vector<uint8_t>& out);

// The header alone, for `makeSlagMetal` and its tests.
void appendSlagMetalHeader(std::string_view entryName, const uint32_t* threadGroupSize, Vector<uint8_t>& out);

} // namespace crucible::importers
