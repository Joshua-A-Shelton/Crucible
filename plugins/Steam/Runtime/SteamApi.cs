using System.Runtime.InteropServices;
using System.Text;

namespace Crucible.Steam;

/// <summary>
/// Valve's steam_api library (ADR 0145), through its flat C API
/// (<c>steam_api_flat.h</c>), each function looked up by name once it's
/// loaded: the library is the developer's, from their Steamworks SDK, beside
/// the game. Written against SDK 1.65; the interfaces' versions are part of
/// their accessors' names, so an SDK without them is refused at load.
/// </summary>
/// <remarks>
/// C++'s bool is one byte: functions returning it return <see cref="byte"/>.
/// Steam Input's action data is packed to one byte (isteaminput.h's
/// <c>#pragma pack( push, 1 )</c>); callback messages use the platform's
/// callback packing (4 on Linux, 8 on Windows), which leaves
/// <see cref="CallbackMsg"/>'s fields at the same offsets either way.
/// </remarks>
internal static unsafe class SteamApi
{
    // The interfaces' versions in SDK 1.65 (steam_api_flat.h).
    private const string UserStatsAccessor = "SteamAPI_SteamUserStats_v013";
    private const string FriendsAccessor = "SteamAPI_SteamFriends_v018";
    private const string UtilsAccessor = "SteamAPI_SteamUtils_v011";
    private const string InputAccessor = "SteamAPI_SteamInput_v007";

    /// <summary>The library's file: steam_api64.dll on Windows, libsteam_api.so on Linux, libsteam_api.dylib on macOS.</summary>
    public static string LibraryFile => OperatingSystem.IsWindows() ? "steam_api64.dll"
        : OperatingSystem.IsMacOS() ? "libsteam_api.dylib"
        : "libsteam_api.so";

    public const int CallbackOverlayActivated = 300 + 31; // GameOverlayActivated_t
    public const int MaxControllers = 16; // STEAM_INPUT_MAX_COUNT
    public const int MaxOrigins = 8; // STEAM_INPUT_MAX_ORIGINS

    [StructLayout(LayoutKind.Sequential)]
    public struct CallbackMsg
    {
        public int SteamUser;
        public int Callback;
        public byte* Param;
        public int ParamSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct DigitalActionData
    {
        public byte State;
        public byte Active;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct AnalogActionData
    {
        public int Mode;
        public float X;
        public float Y;
        public byte Active;
    }

    private static nint _library;

    public static delegate* unmanaged[Cdecl]<byte*, int> InitFlat;
    public static delegate* unmanaged[Cdecl]<void> Shutdown;
    public static delegate* unmanaged[Cdecl]<uint, byte> RestartAppIfNecessary;
    public static delegate* unmanaged[Cdecl]<int> GetHSteamPipe;
    public static delegate* unmanaged[Cdecl]<void> ManualDispatchInit;
    public static delegate* unmanaged[Cdecl]<int, void> ManualDispatchRunFrame;
    public static delegate* unmanaged[Cdecl]<int, CallbackMsg*, byte> ManualDispatchGetNextCallback;
    public static delegate* unmanaged[Cdecl]<int, void> ManualDispatchFreeLastCallback;

    public static delegate* unmanaged[Cdecl]<nint> UserStats;
    public static delegate* unmanaged[Cdecl]<nint, byte*, byte> SetAchievement;
    public static delegate* unmanaged[Cdecl]<nint, byte*, byte*, byte> GetAchievement;
    public static delegate* unmanaged[Cdecl]<nint, byte*, byte> ClearAchievement;
    public static delegate* unmanaged[Cdecl]<nint, byte*, uint, uint, byte> IndicateAchievementProgress;
    public static delegate* unmanaged[Cdecl]<nint, byte*, int*, byte> GetStatInt32;
    public static delegate* unmanaged[Cdecl]<nint, byte*, int, byte> SetStatInt32;
    public static delegate* unmanaged[Cdecl]<nint, byte*, float*, byte> GetStatFloat;
    public static delegate* unmanaged[Cdecl]<nint, byte*, float, byte> SetStatFloat;
    public static delegate* unmanaged[Cdecl]<nint, byte> StoreStats;

    public static delegate* unmanaged[Cdecl]<nint> Friends;
    public static delegate* unmanaged[Cdecl]<nint, byte*, byte*, byte> SetRichPresence;
    public static delegate* unmanaged[Cdecl]<nint, void> ClearRichPresence;

    public static delegate* unmanaged[Cdecl]<nint> Utils;
    public static delegate* unmanaged[Cdecl]<nint, byte> IsSteamInBigPictureMode;
    public static delegate* unmanaged[Cdecl]<nint, int> IsRunningOnSteamHardware;
    public static delegate* unmanaged[Cdecl]<nint, int, int, int, int, int, byte> ShowFloatingGamepadTextInput;

    public static delegate* unmanaged[Cdecl]<nint> Input;
    public static delegate* unmanaged[Cdecl]<nint, byte, byte> InputInit;
    public static delegate* unmanaged[Cdecl]<nint, byte> InputShutdown;
    public static delegate* unmanaged[Cdecl]<nint, byte, void> InputRunFrame;
    public static delegate* unmanaged[Cdecl]<nint, ulong*, int> GetConnectedControllers;
    public static delegate* unmanaged[Cdecl]<nint, byte*, ulong> GetActionSetHandle;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, void> ActivateActionSet;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, void> ActivateActionSetLayer;
    public static delegate* unmanaged[Cdecl]<nint, ulong, void> DeactivateAllActionSetLayers;
    public static delegate* unmanaged[Cdecl]<nint, byte*, ulong> GetDigitalActionHandle;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, DigitalActionData> GetDigitalActionData;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, int*, int> GetDigitalActionOrigins;
    public static delegate* unmanaged[Cdecl]<nint, byte*, ulong> GetAnalogActionHandle;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, AnalogActionData> GetAnalogActionData;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, int*, int> GetAnalogActionOrigins;
    public static delegate* unmanaged[Cdecl]<nint, int, int, uint, byte*> GetGlyphPNGForActionOrigin;

    /// <summary>
    /// Loads the library from beside the game's executable (or its Data
    /// folder; or from <paramref name="folder"/>, for the tests) and looks up
    /// every function. Null if all's well; else why not. Steam isn't started.
    /// </summary>
    public static string? Load(string? folder = null)
    {
        if (_library != 0)
        {
            return null;
        }
        string? own = Path.GetDirectoryName(Environment.ProcessPath);
        // A macOS app bundle's libraries are in Contents/Resources (ADR 0181).
        string? resources = OperatingSystem.IsMacOS() && own is not null ? Path.Combine(Path.GetDirectoryName(own) ?? "", "Resources") : null;
        string?[] folders = folder is not null ? [folder] : [own, resources, AppContext.BaseDirectory];
        string? found = folders.OfType<string>().Select(place => Path.Combine(place, LibraryFile)).FirstOrDefault(File.Exists);
        if (found is null)
        {
            return $"{LibraryFile} isn't beside the game (Build copies it from the Steamworks SDK)";
        }
        if (!NativeLibrary.TryLoad(found, out _library))
        {
            return $"{found} can't be loaded: it isn't Valve's library for this platform";
        }
        List<string> missing = [];
        void* Find(string name)
        {
            if (NativeLibrary.TryGetExport(_library, name, out nint address))
            {
                return (void*)address;
            }
            missing.Add(name);
            return null;
        }
        InitFlat = (delegate* unmanaged[Cdecl]<byte*, int>)Find("SteamAPI_InitFlat");
        Shutdown = (delegate* unmanaged[Cdecl]<void>)Find("SteamAPI_Shutdown");
        RestartAppIfNecessary = (delegate* unmanaged[Cdecl]<uint, byte>)Find("SteamAPI_RestartAppIfNecessary");
        GetHSteamPipe = (delegate* unmanaged[Cdecl]<int>)Find("SteamAPI_GetHSteamPipe");
        ManualDispatchInit = (delegate* unmanaged[Cdecl]<void>)Find("SteamAPI_ManualDispatch_Init");
        ManualDispatchRunFrame = (delegate* unmanaged[Cdecl]<int, void>)Find("SteamAPI_ManualDispatch_RunFrame");
        ManualDispatchGetNextCallback = (delegate* unmanaged[Cdecl]<int, CallbackMsg*, byte>)Find("SteamAPI_ManualDispatch_GetNextCallback");
        ManualDispatchFreeLastCallback = (delegate* unmanaged[Cdecl]<int, void>)Find("SteamAPI_ManualDispatch_FreeLastCallback");

        UserStats = (delegate* unmanaged[Cdecl]<nint>)Find(UserStatsAccessor);
        SetAchievement = (delegate* unmanaged[Cdecl]<nint, byte*, byte>)Find("SteamAPI_ISteamUserStats_SetAchievement");
        GetAchievement = (delegate* unmanaged[Cdecl]<nint, byte*, byte*, byte>)Find("SteamAPI_ISteamUserStats_GetAchievement");
        ClearAchievement = (delegate* unmanaged[Cdecl]<nint, byte*, byte>)Find("SteamAPI_ISteamUserStats_ClearAchievement");
        IndicateAchievementProgress = (delegate* unmanaged[Cdecl]<nint, byte*, uint, uint, byte>)Find("SteamAPI_ISteamUserStats_IndicateAchievementProgress");
        GetStatInt32 = (delegate* unmanaged[Cdecl]<nint, byte*, int*, byte>)Find("SteamAPI_ISteamUserStats_GetStatInt32");
        SetStatInt32 = (delegate* unmanaged[Cdecl]<nint, byte*, int, byte>)Find("SteamAPI_ISteamUserStats_SetStatInt32");
        GetStatFloat = (delegate* unmanaged[Cdecl]<nint, byte*, float*, byte>)Find("SteamAPI_ISteamUserStats_GetStatFloat");
        SetStatFloat = (delegate* unmanaged[Cdecl]<nint, byte*, float, byte>)Find("SteamAPI_ISteamUserStats_SetStatFloat");
        StoreStats = (delegate* unmanaged[Cdecl]<nint, byte>)Find("SteamAPI_ISteamUserStats_StoreStats");

        Friends = (delegate* unmanaged[Cdecl]<nint>)Find(FriendsAccessor);
        SetRichPresence = (delegate* unmanaged[Cdecl]<nint, byte*, byte*, byte>)Find("SteamAPI_ISteamFriends_SetRichPresence");
        ClearRichPresence = (delegate* unmanaged[Cdecl]<nint, void>)Find("SteamAPI_ISteamFriends_ClearRichPresence");

        Utils = (delegate* unmanaged[Cdecl]<nint>)Find(UtilsAccessor);
        IsSteamInBigPictureMode = (delegate* unmanaged[Cdecl]<nint, byte>)Find("SteamAPI_ISteamUtils_IsSteamInBigPictureMode");
        IsRunningOnSteamHardware = (delegate* unmanaged[Cdecl]<nint, int>)Find("SteamAPI_ISteamUtils_IsRunningOnSteamHardware");
        ShowFloatingGamepadTextInput = (delegate* unmanaged[Cdecl]<nint, int, int, int, int, int, byte>)Find("SteamAPI_ISteamUtils_ShowFloatingGamepadTextInput");

        Input = (delegate* unmanaged[Cdecl]<nint>)Find(InputAccessor);
        InputInit = (delegate* unmanaged[Cdecl]<nint, byte, byte>)Find("SteamAPI_ISteamInput_Init");
        InputShutdown = (delegate* unmanaged[Cdecl]<nint, byte>)Find("SteamAPI_ISteamInput_Shutdown");
        InputRunFrame = (delegate* unmanaged[Cdecl]<nint, byte, void>)Find("SteamAPI_ISteamInput_RunFrame");
        GetConnectedControllers = (delegate* unmanaged[Cdecl]<nint, ulong*, int>)Find("SteamAPI_ISteamInput_GetConnectedControllers");
        GetActionSetHandle = (delegate* unmanaged[Cdecl]<nint, byte*, ulong>)Find("SteamAPI_ISteamInput_GetActionSetHandle");
        ActivateActionSet = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, void>)Find("SteamAPI_ISteamInput_ActivateActionSet");
        ActivateActionSetLayer = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, void>)Find("SteamAPI_ISteamInput_ActivateActionSetLayer");
        DeactivateAllActionSetLayers = (delegate* unmanaged[Cdecl]<nint, ulong, void>)Find("SteamAPI_ISteamInput_DeactivateAllActionSetLayers");
        GetDigitalActionHandle = (delegate* unmanaged[Cdecl]<nint, byte*, ulong>)Find("SteamAPI_ISteamInput_GetDigitalActionHandle");
        GetDigitalActionData = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, DigitalActionData>)Find("SteamAPI_ISteamInput_GetDigitalActionData");
        GetDigitalActionOrigins = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, int*, int>)Find("SteamAPI_ISteamInput_GetDigitalActionOrigins");
        GetAnalogActionHandle = (delegate* unmanaged[Cdecl]<nint, byte*, ulong>)Find("SteamAPI_ISteamInput_GetAnalogActionHandle");
        GetAnalogActionData = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, AnalogActionData>)Find("SteamAPI_ISteamInput_GetAnalogActionData");
        GetAnalogActionOrigins = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, int*, int>)Find("SteamAPI_ISteamInput_GetAnalogActionOrigins");
        GetGlyphPNGForActionOrigin = (delegate* unmanaged[Cdecl]<nint, int, int, uint, byte*>)Find("SteamAPI_ISteamInput_GetGlyphPNGForActionOrigin");

        if (missing.Count > 0)
        {
            NativeLibrary.Free(_library);
            _library = 0;
            return $"{LibraryFile} lacks {string.Join(", ", missing.Take(3))}{(missing.Count > 3 ? ", …" : "")}: " +
                   "Crucible is written against Steamworks SDK 1.65; use that SDK, or a newer one with these interfaces";
        }
        return null;
    }

    /// <summary>A string as the C API takes it: UTF-8, ending in a zero.</summary>
    public static byte[] Text(string text)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    /// <summary>A C string from the library, or "" for none.</summary>
    public static string FromText(byte* text) => text is null ? "" : Marshal.PtrToStringUTF8((nint)text) ?? "";
}
