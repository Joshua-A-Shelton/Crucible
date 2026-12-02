# This build's identity (ADR 0146), CrucibleVersion.Build: a hash of the
# engine's sources (src/, plugins/, cmake/, and the top CMakeLists.txt),
# text with its line endings made LF, so two machines with the same engine
# code agree whatever their checkouts' git state. Run at configure and at
# every build; OUT is rewritten only when the hash changes.
#   cmake -DSOURCE=<repository> -DOUT=<CrucibleBuild.g.cs> -P CrucibleBuildId.cmake

file(GLOB_RECURSE files RELATIVE "${SOURCE}" LIST_DIRECTORIES false
    "${SOURCE}/src/*" "${SOURCE}/plugins/*" "${SOURCE}/cmake/*")
list(APPEND files "CMakeLists.txt")
list(FILTER files EXCLUDE REGEX "(^|/)(bin|obj|TestResults)/")
list(SORT files)
set(text_extensions .cs .cpp .h .hpp .c .cmake .in .txt .json .csproj .props .targets .slang .hlsl .crstyle .crplugin .md .xml)
set(all "")
foreach(file IN LISTS files)
    get_filename_component(extension "${file}" LAST_EXT)
    string(TOLOWER "${extension}" extension)
    if(extension IN_LIST text_extensions OR file STREQUAL "CMakeLists.txt")
        file(READ "${SOURCE}/${file}" content)
        string(REPLACE "\r\n" "\n" content "${content}")
        string(SHA256 hash "${content}")
    else()
        file(SHA256 "${SOURCE}/${file}" hash)
    endif()
    string(APPEND all "${file} ${hash}\n")
endforeach()
string(SHA256 build "${all}")
string(SUBSTRING "${build}" 0 16 build)

set(text "// Generated at each build from the engine's sources (ADR 0146). Do not edit.

namespace Crucible;

public static partial class CrucibleVersion
{
    /// <summary>
    /// This build's identity: a hash of the engine's sources, the same on
    /// every machine building the same engine code. A remote build needs the
    /// other machine's to match.
    /// </summary>
    public const string Build = \"${build}\";
}
")
if(EXISTS "${OUT}")
    file(READ "${OUT}" old)
endif()
if(NOT old STREQUAL text)
    file(WRITE "${OUT}" "${text}")
endif()
