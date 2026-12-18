// Crash reports (ADR 0178). The handlers run with the process broken: no
// allocation, no locks, nothing from the C runtime that might take one. On
// Linux and macOS they run in a signal handler (on an alternate stack on the main
// thread, so its stack overflowing is reported too) and use only system
// calls and backtrace() (loaded at install, so it doesn't load anything when
// called). On Windows the faulting thread hands the report to a thread
// started at install, which has a whole stack to unwind and write a minidump
// with, however the faulting one ended up.
// macOS (ADR 0181) has no /proc: modules come from dyld's image list and
// readable memory from vm_region, neither of which locks. Its hardware
// faults are Mach exceptions, which reach the signal handler when no
// exception port takes them; .NET's port passes on faults outside managed
// code, so signals are enough there too.

#include <crucible/Crash.h>
#include <crucible/Version.h>

#include "LogInternal.h"

#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cstdlib>
#include <cstring>

#if defined(_WIN32)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
// After windows.h.
#include <dbghelp.h>
#include <signal.h>
#include <stdlib.h>
#else
#include <dirent.h>
#include <execinfo.h>
#include <fcntl.h>
#include <signal.h>
#include <sys/stat.h>
#include <time.h>
#include <unistd.h>
#if defined(__APPLE__)
#include <mach-o/dyld.h>
#include <mach-o/loader.h>
#include <mach/mach.h>
#include <pthread.h>
#include <sys/ucontext.h>
#else
#include <sys/syscall.h>
#include <ucontext.h>
#endif
#endif

namespace crucible::crash {

namespace {

constexpr size_t longestPath = 1024;
constexpr uint32_t maxFrames = 64;

char folderPath[longestPath] = {};
size_t folderLength = 0;
char whatRan[256] = {};
char lastRun[longestPath] = {};
size_t lastRunLength = 0;
bool installed = false;

// 0: nothing reported; 1: a report is being written; 2: a C# exception was
// reported, and the abort that follows it isn't reported again.
std::atomic<int> state{0};

// The note, built in place.
char note[64 * 1024];
size_t noteLength = 0;

void append(const char* text, size_t length)
{
    length = std::min(length, sizeof(note) - noteLength);
    std::memcpy(note + noteLength, text, length);
    noteLength += length;
}

void append(std::string_view text)
{
    append(text.data(), text.size());
}

void appendDecimal(uint64_t value, int width = 0)
{
    char digits[24];
    int count = 0;
    do
    {
        digits[count++] = static_cast<char>('0' + value % 10);
        value /= 10;
    } while (value != 0);
    while (count < width)
    {
        digits[count++] = '0';
    }
    while (count > 0)
    {
        append(&digits[--count], 1);
    }
}

void appendHex(uint64_t value)
{
    char digits[18] = {'0', 'x'};
    int count = 2;
    bool started = false;
    for (int shift = 60; shift >= 0; shift -= 4)
    {
        const uint32_t digit = (value >> shift) & 0xf;
        if (digit != 0 || started || shift == 0)
        {
            started = true;
            digits[count++] = "0123456789abcdef"[digit];
        }
    }
    append(digits, static_cast<size_t>(count));
}

// A file name without its folders.
std::string_view baseName(std::string_view path)
{
    const size_t slash = path.find_last_of("/\\");
    return slash == std::string_view::npos ? path : path.substr(slash + 1);
}

// The UTC time as crash-YYYY-MM-DD-HHMMSS (sorting as the time does) and as
// a note's line, from seconds since 1970 (Howard Hinnant's civil_from_days).
struct Stamp
{
    char name[32];
    size_t nameLength;
    char text[32];
    size_t textLength;
};

Stamp stampOf(int64_t seconds)
{
    const int64_t days = seconds >= 0 ? seconds / 86400 : (seconds - 86399) / 86400;
    const int64_t ofDay = seconds - days * 86400;
    const int64_t z = days + 719468;
    const int64_t era = (z >= 0 ? z : z - 146096) / 146097;
    const int64_t dayOfEra = z - era * 146097;
    const int64_t yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36524 - dayOfEra / 146096) / 365;
    const int64_t dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
    const int64_t mp = (5 * dayOfYear + 2) / 153;
    const int64_t day = dayOfYear - (153 * mp + 2) / 5 + 1;
    const int64_t month = mp < 10 ? mp + 3 : mp - 9;
    const int64_t year = yearOfEra + era * 400 + (month <= 2 ? 1 : 0);
    const uint64_t parts[] = {
        static_cast<uint64_t>(year),         static_cast<uint64_t>(month),           static_cast<uint64_t>(day),
        static_cast<uint64_t>(ofDay / 3600), static_cast<uint64_t>(ofDay / 60 % 60), static_cast<uint64_t>(ofDay % 60)};
    Stamp stamp{};
    // Built in the note's buffer's tail would be clumsy; a small writer instead.
    auto put = [](char* into, size_t& length, uint64_t value, int width) {
        char digits[24];
        int count = 0;
        do
        {
            digits[count++] = static_cast<char>('0' + value % 10);
            value /= 10;
        } while (value != 0);
        while (count < width)
        {
            digits[count++] = '0';
        }
        while (count > 0)
        {
            into[length++] = digits[--count];
        }
    };
    std::memcpy(stamp.name, "crash-", 6);
    stamp.nameLength = 6;
    const char nameSeparators[] = {'-', '-', '-', 0, 0, 0};
    const char textSeparators[] = {'-', '-', ' ', ':', ':', 0};
    for (int i = 0; i < 6; ++i)
    {
        put(stamp.name, stamp.nameLength, parts[i], i == 0 ? 4 : 2);
        if (nameSeparators[i] != 0)
        {
            stamp.name[stamp.nameLength++] = nameSeparators[i];
        }
        put(stamp.text, stamp.textLength, parts[i], i == 0 ? 4 : 2);
        if (textSeparators[i] != 0)
        {
            stamp.text[stamp.textLength++] = textSeparators[i];
        }
    }
    std::memcpy(stamp.text + stamp.textLength, " UTC", 4);
    stamp.textLength += 4;
    return stamp;
}

// The note's opening: what ran, when, and what failed.
void beginNote(const Stamp& stamp, std::string_view what)
{
    noteLength = 0;
    append("Crucible crash report\n");
    append("Ran: ");
    append(whatRan, std::strlen(whatRan));
    append(" (Crucible ");
    appendDecimal(CRUCIBLE_VERSION_MAJOR);
    append(".");
    appendDecimal(CRUCIBLE_VERSION_MINOR);
    append(".");
    appendDecimal(CRUCIBLE_VERSION_PATCH);
#if defined(CRUCIBLE_SHIPPING)
    append(", shipping");
#elif defined(NDEBUG)
    append(", release");
#else
    append(", debug");
#endif
    append(")\nWhen: ");
    append(stamp.text, stamp.textLength);
    append("\nWhat: ");
    append(what);
    append("\n");
}

// The log's last lines, then the end.
void endNote()
{
    append("Log (last lines):\n");
    for (uint32_t i = 0; i < log::recentCount(); ++i)
    {
        append("  ");
        append(log::recent(i));
        append("\n");
    }
}

// The folder's reports: names of crash-*.txt, at most this many.
constexpr uint32_t maxListed = 64;
struct Listing
{
    char names[maxListed][64];
    uint32_t count = 0;
};

bool isReportName(const char* name)
{
    const size_t length = std::strlen(name);
    return length > 10 && length < 64 && std::strncmp(name, "crash-", 6) == 0 &&
           std::strcmp(name + length - 4, ".txt") == 0;
}

// Oldest first: the names sort as their times do.
void sortListing(Listing& listing)
{
    for (uint32_t i = 1; i < listing.count; ++i)
    {
        char moving[64];
        std::memcpy(moving, listing.names[i], sizeof(moving));
        uint32_t j = i;
        for (; j > 0 && std::strcmp(listing.names[j - 1], moving) > 0; --j)
        {
            std::memcpy(listing.names[j], listing.names[j - 1], sizeof(moving));
        }
        std::memcpy(listing.names[j], moving, sizeof(moving));
    }
}

#if defined(_WIN32)

wchar_t folderWide[longestPath] = {};
using MiniDumpWriteDumpFunction = BOOL(WINAPI*)(HANDLE, DWORD, HANDLE, MINIDUMP_TYPE, PMINIDUMP_EXCEPTION_INFORMATION,
                                                PMINIDUMP_USER_STREAM_INFORMATION, PMINIDUMP_CALLBACK_INFORMATION);
MiniDumpWriteDumpFunction miniDumpWriteDump = nullptr;

// The reporter thread and what it's handed.
HANDLE requested = nullptr;
HANDLE finished = nullptr;
EXCEPTION_POINTERS* requestException = nullptr;
CONTEXT requestContext;
DWORD requestThread = 0;
const char* requestWhat = nullptr;
size_t requestWhatLength = 0;
const char* requestText = nullptr; // a C# exception's
size_t requestTextLength = 0;

bool widen(const char* utf8, size_t length, wchar_t* wide, size_t capacity)
{
    const int count =
        MultiByteToWideChar(CP_UTF8, 0, utf8, static_cast<int>(length), wide, static_cast<int>(capacity - 1));
    if (count <= 0 && length != 0)
    {
        return false;
    }
    wide[count] = 0;
    return true;
}

void makeFolders(wchar_t* path)
{
    for (wchar_t* c = path; *c != 0; ++c)
    {
        if ((*c == L'\\' || *c == L'/') && c != path && c[-1] != L':')
        {
            const wchar_t separator = *c;
            *c = 0;
            CreateDirectoryW(path, nullptr);
            *c = separator;
        }
    }
    CreateDirectoryW(path, nullptr);
}

// folderWide\name.extension
void reportPath(wchar_t* into, const Stamp& stamp, const wchar_t* extension)
{
    wchar_t name[64];
    widen(stamp.name, stamp.nameLength, name, 64);
    wcscpy_s(into, longestPath, folderWide);
    wcscat_s(into, longestPath, L"\\");
    wcscat_s(into, longestPath, name);
    wcscat_s(into, longestPath, extension);
}

void writeFile(const wchar_t* path, const char* text, size_t length)
{
    const HANDLE file = CreateFileW(path, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        return;
    }
    DWORD written = 0;
    WriteFile(file, text, static_cast<DWORD>(length), &written, nullptr);
    CloseHandle(file);
}

void appendModule(uint64_t address)
{
    HMODULE module = nullptr;
    wchar_t wide[MAX_PATH];
    char utf8[MAX_PATH * 3];
    if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                           reinterpret_cast<LPCWSTR>(address), &module) &&
        GetModuleFileNameW(module, wide, MAX_PATH) != 0)
    {
        const int length = WideCharToMultiByte(CP_UTF8, 0, wide, -1, utf8, sizeof(utf8), nullptr, nullptr);
        if (length > 1)
        {
            append(baseName({utf8, static_cast<size_t>(length - 1)}));
            append("+");
            appendHex(address - reinterpret_cast<uint64_t>(module));
            return;
        }
    }
    append("(generated code)"); // .NET's JIT: in no module
}

// Walks a copy of the context up the stack by the modules' unwind tables
// (.NET registers its generated code's), reading the stack through
// ReadProcessMemory so a broken one ends the walk instead of faulting.
void appendStack(CONTEXT context)
{
    append("Stack:\n");
    for (uint32_t frame = 0; frame < maxFrames; ++frame)
    {
#if defined(_M_ARM64)
        const DWORD64 pc = context.Pc;
#else
        const DWORD64 pc = context.Rip;
#endif
        if (pc == 0)
        {
            break;
        }
        append("  #");
        appendDecimal(frame);
        append(" ");
        appendHex(pc);
        append(" ");
        appendModule(pc);
        append("\n");
        DWORD64 imageBase = 0;
        PRUNTIME_FUNCTION function = RtlLookupFunctionEntry(pc, &imageBase, nullptr);
        if (function == nullptr)
        {
            // A leaf: on x64 its return address is on top of the stack; on
            // ARM64 it's in the link register.
#if defined(_M_ARM64)
            if (context.Lr == pc)
            {
                break;
            }
            context.Pc = context.Lr;
#else
            DWORD64 returnAddress = 0;
            SIZE_T read = 0;
            if (!ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<const void*>(context.Rsp), &returnAddress,
                                   sizeof(returnAddress), &read))
            {
                break;
            }
            context.Rip = returnAddress;
            context.Rsp += 8;
#endif
            continue;
        }
        void* handlerData = nullptr;
        DWORD64 establisher = 0;
        RtlVirtualUnwind(UNW_FLAG_NHANDLER, imageBase, pc, function, &context, &handlerData, &establisher, nullptr);
    }
}

void describe(const EXCEPTION_RECORD& record, char* into, size_t& length)
{
    const char* name = nullptr;
    switch (record.ExceptionCode)
    {
    case EXCEPTION_ACCESS_VIOLATION:
        name = "an access violation";
        break;
    case EXCEPTION_STACK_OVERFLOW:
        name = "a stack overflow";
        break;
    case EXCEPTION_ILLEGAL_INSTRUCTION:
        name = "an illegal instruction";
        break;
    case EXCEPTION_INT_DIVIDE_BY_ZERO:
        name = "an integer division by zero";
        break;
    case EXCEPTION_IN_PAGE_ERROR:
        name = "a page that couldn't be read in";
        break;
    case EXCEPTION_PRIV_INSTRUCTION:
        name = "a privileged instruction";
        break;
    case EXCEPTION_DATATYPE_MISALIGNMENT:
        name = "a misaligned access";
        break;
    case 0xC0000409:
        name = "a security check failure (a /GS cookie or a fail-fast)";
        break;
    default:
        name = "exception";
        break;
    }
    const size_t start = noteLength;
    append(name);
    append(" (");
    appendHex(record.ExceptionCode);
    append(")");
    if (record.ExceptionCode == EXCEPTION_ACCESS_VIOLATION && record.NumberParameters >= 2)
    {
        append(record.ExceptionInformation[0] == 0   ? ", reading "
               : record.ExceptionInformation[0] == 8 ? ", executing "
                                                     : ", writing ");
        appendHex(record.ExceptionInformation[1]);
    }
    length = std::min(noteLength - start, size_t{255});
    std::memcpy(into, note + start, length);
    noteLength = start;
}

// On the reporter thread: the note and minidump for what's requested.
void writeRequested()
{
    FILETIME now;
    GetSystemTimeAsFileTime(&now);
    const uint64_t ticks = (static_cast<uint64_t>(now.dwHighDateTime) << 32) | now.dwLowDateTime;
    const Stamp stamp = stampOf(static_cast<int64_t>(ticks / 10'000'000ull) - 11'644'473'600ll);
    char what[256];
    size_t whatLength = 0;
    if (requestException != nullptr)
    {
        describe(*requestException->ExceptionRecord, what, whatLength);
    }
    else
    {
        whatLength = std::min(requestWhatLength, sizeof(what));
        std::memcpy(what, requestWhat, whatLength);
    }
    beginNote(stamp, {what, whatLength});
    append("Thread: ");
    appendDecimal(requestThread);
    append("\n");
    if (requestText != nullptr)
    {
        append(requestText, requestTextLength);
        append("\n");
    }
    else
    {
        if (requestException != nullptr)
        {
            append("At: ");
            appendHex(reinterpret_cast<uint64_t>(requestException->ExceptionRecord->ExceptionAddress));
            append(" ");
            appendModule(reinterpret_cast<uint64_t>(requestException->ExceptionRecord->ExceptionAddress));
            append("\n");
        }
        appendStack(requestException != nullptr ? *requestException->ContextRecord : requestContext);
    }
    wchar_t notePath[longestPath];
    wchar_t dumpPath[longestPath];
    if (folderWide[0] != 0)
    {
        makeFolders(folderWide);
        reportPath(dumpPath, stamp, L".dmp");
        bool dumped = false;
        if (miniDumpWriteDump != nullptr)
        {
            const HANDLE file =
                CreateFileW(dumpPath, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            if (file != INVALID_HANDLE_VALUE)
            {
                MINIDUMP_EXCEPTION_INFORMATION exception{requestThread, requestException, FALSE};
                dumped = miniDumpWriteDump(GetCurrentProcess(), GetCurrentProcessId(), file,
                                           static_cast<MINIDUMP_TYPE>(MiniDumpWithThreadInfo |
                                                                      MiniDumpWithIndirectlyReferencedMemory |
                                                                      MiniDumpWithUnloadedModules),
                                           requestException != nullptr ? &exception : nullptr, nullptr, nullptr) != 0;
                CloseHandle(file);
                if (!dumped)
                {
                    DeleteFileW(dumpPath);
                }
            }
        }
        if (dumped)
        {
            append("Minidump: ");
            append(stamp.name, stamp.nameLength);
            append(".dmp\n");
        }
    }
    endNote();
    // stderr, the log file, the folder.
    DWORD written = 0;
    const HANDLE error = GetStdHandle(STD_ERROR_HANDLE);
    const char heading[] = "crucible: crashed:\n";
    if (error != nullptr && error != INVALID_HANDLE_VALUE)
    {
        WriteFile(error, heading, sizeof(heading) - 1, &written, nullptr);
        WriteFile(error, note, static_cast<DWORD>(noteLength), &written, nullptr);
    }
    log::writeToFileRaw(heading, sizeof(heading) - 1);
    log::writeToFileRaw(note, noteLength);
    if (folderWide[0] != 0)
    {
        reportPath(notePath, stamp, L".txt");
        writeFile(notePath, note, noteLength);
        wchar_t marker[longestPath];
        wcscpy_s(marker, longestPath, folderWide);
        wcscat_s(marker, longestPath, L"\\last-crash");
        char utf8[longestPath * 3];
        const int length = WideCharToMultiByte(CP_UTF8, 0, notePath, -1, utf8, sizeof(utf8), nullptr, nullptr);
        if (length > 1)
        {
            writeFile(marker, utf8, static_cast<size_t>(length - 1));
        }
    }
}

DWORD WINAPI reporter(void*)
{
    WaitForSingleObject(requested, INFINITE);
    writeRequested();
    SetEvent(finished);
    return 0;
}

// Hands the report to the reporter thread and waits for it.
void requestReport()
{
    requestThread = GetCurrentThreadId();
    SetEvent(requested);
    WaitForSingleObject(finished, 30'000);
}

// True if this call reports; another thread already reporting waits forever,
// for the process to end.
bool claim()
{
    int expected = 0;
    if (state.compare_exchange_strong(expected, 1))
    {
        return true;
    }
    if (expected == 1)
    {
        Sleep(INFINITE);
    }
    return false;
}

LONG WINAPI onException(EXCEPTION_POINTERS* exception)
{
    if (claim())
    {
        requestException = exception;
        requestReport();
    }
    TerminateProcess(GetCurrentProcess(), exception->ExceptionRecord->ExceptionCode);
    return EXCEPTION_EXECUTE_HANDLER;
}

// The Windows folder, where the system's and drivers' modules are: code that
// may fault on purpose and handle it.
wchar_t windowsFolder[MAX_PATH] = {};
size_t windowsFolderLength = 0;

bool isFatal(DWORD code)
{
    switch (code)
    {
    case EXCEPTION_ACCESS_VIOLATION:
    case EXCEPTION_STACK_OVERFLOW:
    case EXCEPTION_ILLEGAL_INSTRUCTION:
    case EXCEPTION_PRIV_INSTRUCTION:
    case EXCEPTION_INT_DIVIDE_BY_ZERO:
    case EXCEPTION_IN_PAGE_ERROR:
    case EXCEPTION_DATATYPE_MISALIGNMENT:
    case EXCEPTION_ARRAY_BOUNDS_EXCEEDED:
        return true;
    default:
        return false;
    }
}

// .NET ends the process itself (a fail-fast, which skips the unhandled
// exception filter) when a fault in native code reaches a C# frame, so a
// fault is taken here first, before any frame's handler: last of the
// vectored handlers, after .NET's own have turned a fault in C# code into
// a NullReferenceException. Only a fault in a module outside the Windows
// folder (Crucible's, a game's, a library shipped with it); one in the
// system's or a driver's code may be handled where it happened, and one in
// generated code (no module) is the runtime's.
LONG WINAPI onVectored(EXCEPTION_POINTERS* exception)
{
    if (!isFatal(exception->ExceptionRecord->ExceptionCode))
    {
        return EXCEPTION_CONTINUE_SEARCH;
    }
    HMODULE module = nullptr;
    wchar_t path[MAX_PATH];
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            static_cast<LPCWSTR>(exception->ExceptionRecord->ExceptionAddress), &module))
    {
        return EXCEPTION_CONTINUE_SEARCH;
    }
    const DWORD length = GetModuleFileNameW(module, path, MAX_PATH);
    if (length == 0 || (windowsFolderLength != 0 && length > windowsFolderLength &&
                        CompareStringOrdinal(path, static_cast<int>(windowsFolderLength), windowsFolder,
                                             static_cast<int>(windowsFolderLength), TRUE) == CSTR_EQUAL &&
                        (path[windowsFolderLength] == L'\\' || path[windowsFolderLength] == L'/')))
    {
        return EXCEPTION_CONTINUE_SEARCH;
    }
    return onException(exception);
}

void reportHere(const char* what)
{
    if (claim())
    {
        RtlCaptureContext(&requestContext);
        requestWhat = what;
        requestWhatLength = std::strlen(what);
        requestReport();
    }
    TerminateProcess(GetCurrentProcess(), 3);
}

void onAbort(int)
{
    reportHere("abort()");
}

void onInvalidParameter(const wchar_t*, const wchar_t*, const wchar_t*, unsigned int, uintptr_t)
{
    reportHere("an invalid parameter passed to a C runtime function");
}

void onPureCall()
{
    reportHere("a pure virtual function called");
}

void listReports(Listing& listing)
{
    wchar_t pattern[longestPath];
    wcscpy_s(pattern, longestPath, folderWide);
    wcscat_s(pattern, longestPath, L"\\crash-*.txt");
    WIN32_FIND_DATAW found;
    const HANDLE search = FindFirstFileW(pattern, &found);
    if (search == INVALID_HANDLE_VALUE)
    {
        return;
    }
    do
    {
        char name[64 * 3];
        if (WideCharToMultiByte(CP_UTF8, 0, found.cFileName, -1, name, sizeof(name), nullptr, nullptr) > 0 &&
            isReportName(name) && listing.count < maxListed)
        {
            std::memcpy(listing.names[listing.count++], name, std::strlen(name) + 1);
        }
    } while (FindNextFileW(search, &found));
    FindClose(search);
}

void removeReport(const char* name)
{
    wchar_t wide[64];
    widen(name, std::strlen(name) - 4, wide, 64);
    for (const wchar_t* extension : {L".txt", L".dmp"})
    {
        wchar_t path[longestPath];
        wcscpy_s(path, longestPath, folderWide);
        wcscat_s(path, longestPath, L"\\");
        wcscat_s(path, longestPath, wide);
        wcscat_s(path, longestPath, extension);
        DeleteFileW(path);
    }
}

// The last run's note, from the marker it left; the marker removed.
void findLastRun()
{
    wchar_t marker[longestPath];
    wcscpy_s(marker, longestPath, folderWide);
    wcscat_s(marker, longestPath, L"\\last-crash");
    const HANDLE file = CreateFileW(marker, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        return;
    }
    DWORD read = 0;
    ReadFile(file, lastRun, sizeof(lastRun) - 1, &read, nullptr);
    CloseHandle(file);
    DeleteFileW(marker);
    wchar_t path[longestPath];
    lastRunLength =
        widen(lastRun, read, path, longestPath) && GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES ? read : 0;
}

bool installPlatform()
{
    if (folderLength != 0 && !widen(folderPath, folderLength, folderWide, longestPath))
    {
        return false;
    }
    if (const HMODULE dbghelp = LoadLibraryW(L"dbghelp.dll"))
    {
        miniDumpWriteDump = reinterpret_cast<MiniDumpWriteDumpFunction>(GetProcAddress(dbghelp, "MiniDumpWriteDump"));
    }
    requested = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    finished = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (requested == nullptr || finished == nullptr ||
        CreateThread(nullptr, 256 * 1024, reporter, nullptr, 0, nullptr) == nullptr)
    {
        return false;
    }
    // No "stopped working" box from Windows Error Reporting: the report is
    // Crucible's, and the game has already ended.
    SetErrorMode(GetErrorMode() | SEM_NOGPFAULTERRORBOX);
    windowsFolderLength = GetWindowsDirectoryW(windowsFolder, MAX_PATH);
    if (windowsFolderLength >= MAX_PATH)
    {
        windowsFolderLength = 0;
    }
    AddVectoredExceptionHandler(0, onVectored);
    SetUnhandledExceptionFilter(onException);
    signal(SIGABRT, onAbort);
    _set_abort_behavior(0, _WRITE_ABORT_MSG | _CALL_REPORTFAULT);
    _set_invalid_parameter_handler(onInvalidParameter);
    _set_purecall_handler(onPureCall);
    return true;
}

#else

constexpr int handled[] = {SIGSEGV, SIGBUS, SIGILL, SIGFPE, SIGABRT, SIGTRAP};
alignas(16) char alternateStack[128 * 1024];
#if !defined(__APPLE__)
char maps[1024 * 1024]; // /proc/self/maps, read at the crash
size_t mapsLength = 0;
#endif

uint64_t threadId()
{
#if defined(__APPLE__)
    uint64_t id = 0;
    pthread_threadid_np(nullptr, &id);
    return id;
#else
    return static_cast<uint64_t>(::syscall(SYS_gettid));
#endif
}

void writeAll(int descriptor, const char* text, size_t length)
{
    while (length > 0)
    {
        const ssize_t written = ::write(descriptor, text, length);
        if (written <= 0)
        {
            return;
        }
        text += written;
        length -= static_cast<size_t>(written);
    }
}

#if defined(__APPLE__)

void readMaps()
{
    // Nothing to read ahead: dyld's list and vm_region are asked as needed.
}

// The image (executable or library) whose segment holds the address, and
// the address's offset from the image's start, as atos takes it with -l.
void appendModule(uint64_t address)
{
    const uint32_t count = _dyld_image_count();
    for (uint32_t i = 0; i < count; ++i)
    {
        const mach_header_64* header = reinterpret_cast<const mach_header_64*>(_dyld_get_image_header(i));
        if (header == nullptr || header->magic != MH_MAGIC_64)
        {
            continue;
        }
        const uint64_t slide = static_cast<uint64_t>(_dyld_get_image_vmaddr_slide(i));
        const char* command = reinterpret_cast<const char*>(header + 1);
        for (uint32_t c = 0; c < header->ncmds; ++c)
        {
            const load_command* load = reinterpret_cast<const load_command*>(command);
            if (load->cmd == LC_SEGMENT_64)
            {
                const segment_command_64* segment = reinterpret_cast<const segment_command_64*>(load);
                const uint64_t start = segment->vmaddr + slide;
                if (segment->vmsize != 0 && address >= start && address < start + segment->vmsize)
                {
                    const char* path = _dyld_get_image_name(i);
                    append(path != nullptr ? baseName({path, std::strlen(path)}) : std::string_view("?"));
                    append("+");
                    appendHex(address - reinterpret_cast<uint64_t>(header));
                    return;
                }
            }
            command += load->cmdsize;
        }
    }
    // .NET's JIT code is in no image.
    append("(generated code)");
}

#else

void readMaps()
{
    mapsLength = 0;
    const int descriptor = ::open("/proc/self/maps", O_RDONLY | O_CLOEXEC);
    if (descriptor < 0)
    {
        return;
    }
    ssize_t read = 0;
    while (mapsLength < sizeof(maps) && (read = ::read(descriptor, maps + mapsLength, sizeof(maps) - mapsLength)) > 0)
    {
        mapsLength += static_cast<size_t>(read);
    }
    ::close(descriptor);
}

uint64_t parseHex(const char*& c, const char* end)
{
    uint64_t value = 0;
    for (; c < end; ++c)
    {
        const char d = *c;
        const int digit = d >= '0' && d <= '9' ? d - '0' : d >= 'a' && d <= 'f' ? d - 'a' + 10 : -1;
        if (digit < 0)
        {
            break;
        }
        value = value * 16 + static_cast<uint64_t>(digit);
    }
    return value;
}

// "start-end perms offset dev inode path": the file holding the address and
// the address's offset in it.
void appendModule(uint64_t address)
{
    const char* line = maps;
    const char* end = maps + mapsLength;
    while (line < end)
    {
        const char* lineEnd = static_cast<const char*>(std::memchr(line, '\n', static_cast<size_t>(end - line)));
        if (lineEnd == nullptr)
        {
            lineEnd = end;
        }
        const char* c = line;
        const uint64_t start = parseHex(c, lineEnd);
        ++c;
        const uint64_t stop = parseHex(c, lineEnd);
        if (address >= start && address < stop)
        {
            c = static_cast<const char*>(std::memchr(c, ' ', static_cast<size_t>(lineEnd - c)));
            c = c != nullptr ? static_cast<const char*>(std::memchr(c + 1, ' ', static_cast<size_t>(lineEnd - c - 1)))
                             : nullptr;
            const uint64_t offset = c != nullptr ? parseHex(++c, lineEnd) : 0;
            const char* path = static_cast<const char*>(std::memchr(line, '/', static_cast<size_t>(lineEnd - line)));
            // .NET's JIT maps its code from a memfd: no file to look it up in.
            if (path != nullptr && std::strncmp(path, "/memfd:", 7) != 0)
            {
                append(baseName({path, static_cast<size_t>(lineEnd - path)}));
                append("+");
                appendHex(address - start + offset);
            }
            else
            {
                append("(generated code)");
            }
            return;
        }
        line = lineEnd + 1;
    }
    append("?");
}

#endif

const char* signalName(int number)
{
    switch (number)
    {
    case SIGSEGV:
        return "SIGSEGV (a segmentation fault)";
    case SIGBUS:
        return "SIGBUS (a bus error)";
    case SIGILL:
        return "SIGILL (an illegal instruction)";
    case SIGFPE:
        return "SIGFPE (an arithmetic error)";
    case SIGABRT:
        return "SIGABRT (abort())";
    case SIGTRAP:
        return "SIGTRAP (a trap)";
    default:
        return "a signal";
    }
}

// Whether [address, address + size) is in a readable mapping.
#if defined(__APPLE__)
bool readable(uint64_t address, uint64_t size)
{
    vm_address_t region = static_cast<vm_address_t>(address);
    vm_size_t regionSize = 0;
    vm_region_basic_info_data_64_t info{};
    mach_msg_type_number_t infoCount = VM_REGION_BASIC_INFO_COUNT_64;
    mach_port_t object = MACH_PORT_NULL;
    if (vm_region_64(mach_task_self(), &region, &regionSize, VM_REGION_BASIC_INFO_64,
                     reinterpret_cast<vm_region_info_t>(&info), &infoCount, &object) != KERN_SUCCESS)
    {
        return false;
    }
    // vm_region gives the region at or after the address.
    return region <= address && address + size <= region + regionSize && (info.protection & VM_PROT_READ) != 0;
}
#else
bool readable(uint64_t address, uint64_t size)
{
    const char* line = maps;
    const char* end = maps + mapsLength;
    while (line < end)
    {
        const char* lineEnd = static_cast<const char*>(std::memchr(line, '\n', static_cast<size_t>(end - line)));
        if (lineEnd == nullptr)
        {
            lineEnd = end;
        }
        const char* c = line;
        const uint64_t start = parseHex(c, lineEnd);
        ++c;
        const uint64_t stop = parseHex(c, lineEnd);
        if (address >= start && address + size <= stop)
        {
            return c + 1 < lineEnd && c[1] == 'r';
        }
        line = lineEnd + 1;
    }
    return false;
}
#endif

uint64_t faultingFramePointer(void* contextPointer)
{
    const ucontext_t* context = static_cast<const ucontext_t*>(contextPointer);
    if (context == nullptr)
    {
        return 0;
    }
#if defined(__APPLE__) && defined(__aarch64__)
    return static_cast<uint64_t>(__darwin_arm_thread_state64_get_fp(context->uc_mcontext->__ss));
#elif defined(__x86_64__)
    return static_cast<uint64_t>(context->uc_mcontext.gregs[REG_RBP]);
#elif defined(__aarch64__)
    return context->uc_mcontext.regs[29];
#else
    return 0;
#endif
}

uint64_t faultingPc(void* contextPointer)
{
    const ucontext_t* context = static_cast<const ucontext_t*>(contextPointer);
    if (context == nullptr)
    {
        return 0;
    }
#if defined(__APPLE__) && defined(__aarch64__)
    return static_cast<uint64_t>(__darwin_arm_thread_state64_get_pc(context->uc_mcontext->__ss));
#elif defined(__x86_64__)
    return static_cast<uint64_t>(context->uc_mcontext.gregs[REG_RIP]);
#elif defined(__aarch64__)
    return context->uc_mcontext.pc;
#else
    return 0;
#endif
}

Stamp now()
{
    timespec time{};
    clock_gettime(CLOCK_REALTIME, &time);
    return stampOf(time.tv_sec);
}

void reportPath(char* into, const Stamp& stamp, const char* extension)
{
    size_t length = 0;
    std::memcpy(into, folderPath, folderLength);
    length = folderLength;
    into[length++] = '/';
    std::memcpy(into + length, stamp.name, stamp.nameLength);
    length += stamp.nameLength;
    std::memcpy(into + length, extension, std::strlen(extension) + 1);
}

void makeFolders()
{
    char path[longestPath];
    std::memcpy(path, folderPath, folderLength + 1);
    for (char* c = path + 1; *c != 0; ++c)
    {
        if (*c == '/')
        {
            *c = 0;
            ::mkdir(path, 0755);
            *c = '/';
        }
    }
    ::mkdir(path, 0755);
}

void writeFile(const char* path, const char* text, size_t length)
{
    const int descriptor = ::open(path, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (descriptor >= 0)
    {
        writeAll(descriptor, text, length);
        ::close(descriptor);
    }
}

// The note, written out: stderr, the log file, the folder.
void finish(const Stamp& stamp)
{
    endNote();
    const char heading[] = "crucible: crashed:\n";
    writeAll(STDERR_FILENO, heading, sizeof(heading) - 1);
    writeAll(STDERR_FILENO, note, noteLength);
    log::writeToFileRaw(heading, sizeof(heading) - 1);
    log::writeToFileRaw(note, noteLength);
    if (folderLength != 0)
    {
        makeFolders();
        char path[longestPath + 64];
        reportPath(path, stamp, ".txt");
        writeFile(path, note, noteLength);
        char marker[longestPath + 16];
        std::memcpy(marker, folderPath, folderLength);
        std::memcpy(marker + folderLength, "/last-crash", 12);
        writeFile(marker, path, std::strlen(path));
    }
}

void onSignal(int number, siginfo_t* info, void* contextPointer)
{
    int expected = 0;
    if (state.compare_exchange_strong(expected, 1))
    {
        const Stamp stamp = now();
        beginNote(stamp, signalName(number));
        append("Thread: ");
        appendDecimal(threadId());
        append("\n");
        readMaps();
        const uint64_t pc = faultingPc(contextPointer);
        if (pc != 0)
        {
            append("At: ");
            appendHex(pc);
            append(" ");
            appendModule(pc);
            if (number == SIGSEGV || number == SIGBUS)
            {
                append(", touching ");
                appendHex(reinterpret_cast<uint64_t>(info->si_addr));
            }
            append("\n");
        }
        // The handler's own frames first, then the signal's frame, then the
        // crashed code's: shown from the faulting address on, when it's found.
        void* frames[maxFrames];
        int count = backtrace(frames, static_cast<int>(maxFrames));
        int first = 0;
        for (int i = 0; i < count && pc != 0; ++i)
        {
            if (reinterpret_cast<uint64_t>(frames[i]) == pc)
            {
                first = i;
                break;
            }
        }
        if (pc != 0 && (first == 0 && (count == 0 || reinterpret_cast<uint64_t>(frames[0]) != pc)))
        {
            // The faulting code isn't on the handler's stack as backtrace()
            // sees it (a runtime's handler called this one, unwinding no
            // further): walked by its frame pointers instead, which code
            // built without them cuts short.
            append("Stack (by frame pointers):\n  #0 ");
            appendHex(pc);
            append(" ");
            appendModule(pc);
            append("\n");
            uint64_t framePointer = faultingFramePointer(contextPointer);
            for (uint32_t frame = 1; frame < maxFrames; ++frame)
            {
                if (framePointer == 0 || framePointer % sizeof(uint64_t) != 0 || !readable(framePointer, 16))
                {
                    break;
                }
                const uint64_t* record = reinterpret_cast<const uint64_t*>(framePointer);
                const uint64_t returnAddress = record[1];
                if (returnAddress == 0)
                {
                    break;
                }
                append("  #");
                appendDecimal(frame);
                append(" ");
                appendHex(returnAddress);
                append(" ");
                appendModule(returnAddress);
                append("\n");
                if (record[0] <= framePointer)
                {
                    break;
                }
                framePointer = record[0];
            }
            finish(stamp);
            count = 0;
        }
        else
        {
            append("Stack:\n");
        }
        for (int i = first; i < count; ++i)
        {
            append("  #");
            appendDecimal(static_cast<uint64_t>(i - first));
            append(" ");
            appendHex(reinterpret_cast<uint64_t>(frames[i]));
            append(" ");
            appendModule(reinterpret_cast<uint64_t>(frames[i]));
            append("\n");
        }
        if (count != 0)
        {
            finish(stamp);
        }
    }
    else if (expected == 1)
    {
        for (;;)
        {
            ::pause(); // another thread is reporting, then ends the process
        }
    }
    // Ended by the signal as if no handler had been there.
    struct sigaction fallback{};
    fallback.sa_handler = SIG_DFL;
    sigemptyset(&fallback.sa_mask);
    sigaction(number, &fallback, nullptr);
    sigset_t unblock;
    sigemptyset(&unblock);
    sigaddset(&unblock, number);
    pthread_sigmask(SIG_UNBLOCK, &unblock, nullptr);
    ::raise(number);
    ::_exit(128 + number);
}

void listReports(Listing& listing)
{
    DIR* directory = ::opendir(folderPath);
    if (directory == nullptr)
    {
        return;
    }
    while (const dirent* entry = ::readdir(directory))
    {
        if (isReportName(entry->d_name) && listing.count < maxListed)
        {
            std::memcpy(listing.names[listing.count++], entry->d_name, std::strlen(entry->d_name) + 1);
        }
    }
    ::closedir(directory);
}

void removeReport(const char* name)
{
    char path[longestPath + 64];
    std::memcpy(path, folderPath, folderLength);
    path[folderLength] = '/';
    const size_t length = std::strlen(name);
    std::memcpy(path + folderLength + 1, name, length + 1);
    ::unlink(path);
    std::memcpy(path + folderLength + 1 + length - 4, ".dmp", 5);
    ::unlink(path);
}

void findLastRun()
{
    char marker[longestPath + 16];
    std::memcpy(marker, folderPath, folderLength);
    std::memcpy(marker + folderLength, "/last-crash", 12);
    const int descriptor = ::open(marker, O_RDONLY | O_CLOEXEC);
    if (descriptor < 0)
    {
        return;
    }
    const ssize_t read = ::read(descriptor, lastRun, sizeof(lastRun) - 1);
    ::close(descriptor);
    ::unlink(marker);
    lastRun[read > 0 ? read : 0] = 0;
    struct stat status{};
    lastRunLength = read > 0 && ::stat(lastRun, &status) == 0 ? static_cast<size_t>(read) : 0;
}

bool installPlatform()
{
    // backtrace() loads libgcc's unwinder the first time: not in a handler.
    void* frames[4];
    backtrace(frames, 4);
    stack_t stack{};
    stack.ss_sp = alternateStack;
    stack.ss_size = sizeof(alternateStack);
    if (sigaltstack(&stack, nullptr) != 0)
    {
        return false;
    }
    struct sigaction action{};
    action.sa_sigaction = onSignal;
    action.sa_flags = SA_SIGINFO | SA_ONSTACK;
    sigemptyset(&action.sa_mask);
    for (const int number : handled)
    {
        sigaction(number, &action, nullptr);
    }
    return true;
}

#endif

} // namespace

bool install(std::string_view utf8Folder, std::string_view utf8What)
{
    if (installed || utf8Folder.size() >= longestPath)
    {
        return false;
    }
    std::memcpy(folderPath, utf8Folder.data(), utf8Folder.size());
    folderPath[utf8Folder.size()] = 0;
    folderLength = utf8Folder.size();
    while (folderLength > 1 && (folderPath[folderLength - 1] == '/' || folderPath[folderLength - 1] == '\\'))
    {
        folderPath[--folderLength] = 0;
    }
    const size_t whatLength = std::min(utf8What.size(), sizeof(whatRan) - 1);
    std::memcpy(whatRan, utf8What.data(), whatLength);
    whatRan[whatLength] = 0;
    if (!installPlatform())
    {
        return false;
    }
    installed = true;
    if (folderLength != 0)
    {
        findLastRun();
        // The newest kept; room made for this run's.
        static Listing listing;
        listing.count = 0;
        listReports(listing);
        sortListing(listing);
        for (uint32_t i = 0; i + keptReports < listing.count; ++i)
        {
            removeReport(listing.names[i]);
        }
    }
    return true;
}

std::string_view folder()
{
    return {folderPath, folderLength};
}

std::string_view lastRunCrash()
{
    return {lastRun, lastRunLength};
}

void reportManaged(std::string_view text)
{
    if (!installed)
    {
        return;
    }
#if defined(_WIN32)
    if (claim())
    {
        requestException = nullptr;
        RtlCaptureContext(&requestContext);
        static const char what[] = "a C# exception nothing caught";
        requestWhat = what;
        requestWhatLength = sizeof(what) - 1;
        requestText = text.data();
        requestTextLength = text.size();
        requestReport();
        state.store(2);
    }
#else
    int expected = 0;
    if (state.compare_exchange_strong(expected, 1))
    {
        const Stamp stamp = now();
        beginNote(stamp, "a C# exception nothing caught");
        append("Thread: ");
        appendDecimal(threadId());
        append("\n");
        append(text);
        append("\n");
        finish(stamp);
        state.store(2);
    }
#endif
}

bool reportNativeFault(uint64_t address, std::string_view text)
{
#if defined(_WIN32)
    // The executable's sections: is the address in one that's code, but not
    // NativeAOT's compiled C#?
    const auto* base = reinterpret_cast<const uint8_t*>(GetModuleHandleW(nullptr));
    const auto* dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    const auto* headers = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    const IMAGE_SECTION_HEADER* section = IMAGE_FIRST_SECTION(headers);
    const uint64_t offset = address - reinterpret_cast<uint64_t>(base);
    bool native = false;
    for (WORD i = 0; i < headers->FileHeader.NumberOfSections; ++i, ++section)
    {
        if (offset >= section->VirtualAddress && offset < section->VirtualAddress + section->Misc.VirtualSize)
        {
            native = (section->Characteristics & IMAGE_SCN_MEM_EXECUTE) != 0 &&
                     std::memcmp(section->Name, ".managed", 8) != 0;
            break;
        }
    }
    if (!installed || !native || !claim())
    {
        return false;
    }
    requestException = nullptr;
    RtlCaptureContext(&requestContext);
    static const char what[] = "a fault in native code (NativeAOT made it a C# exception)";
    requestWhat = what;
    requestWhatLength = sizeof(what) - 1;
    requestText = text.data();
    requestTextLength = text.size();
    requestReport();
    TerminateProcess(GetCurrentProcess(), EXCEPTION_ACCESS_VIOLATION);
    return true;
#else
    (void)address;
    (void)text;
    return false;
#endif
}

void crashForTest(uint32_t kind)
{
    if (kind == 1)
    {
        std::abort();
    }
    volatile int* nowhere = nullptr;
    *nowhere = 1;
}

} // namespace crucible::crash
