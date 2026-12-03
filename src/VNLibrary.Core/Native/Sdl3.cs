using System.Runtime.InteropServices;

namespace VNLibrary.Core.Native;

/// <summary>Minimal SDL3 gamepad bindings (SDL3.dll ships next to the executable).</summary>
internal static unsafe class Sdl3
{
    private const string Lib = "SDL3";

    public const uint SDL_INIT_JOYSTICK = 0x00000200, SDL_INIT_GAMEPAD = 0x00002000, SDL_INIT_EVENTS = 0x00004000;

    public const uint SDL_EVENT_GAMEPAD_AXIS_MOTION = 0x650, SDL_EVENT_GAMEPAD_BUTTON_DOWN = 0x651,
        SDL_EVENT_GAMEPAD_BUTTON_UP = 0x652, SDL_EVENT_GAMEPAD_ADDED = 0x653, SDL_EVENT_GAMEPAD_REMOVED = 0x654;

    public const int AXIS_LEFTX = 0, AXIS_LEFTY = 1, AXIS_RIGHTX = 2, AXIS_RIGHTY = 3, AXIS_LEFT_TRIGGER = 4, AXIS_RIGHT_TRIGGER = 5;
    public const int BUTTON_COUNT = 26;

    /// <summary>SDL_Event is a 128-byte union.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    public struct SDL_Event
    {
        public uint type;
        public uint reserved;
        public ulong timestamp;
        public uint which;   // SDL_JoystickID for gamepad events
        public byte button;  // gamepad button events
        public byte down;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SDL_Init(uint flags);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_QuitSubSystem(uint flags);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_Quit();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_GetError();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetVersion();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint* SDL_GetGamepads(out int count);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_free(void* mem);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_OpenGamepad(uint instanceId);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_CloseGamepad(nint gamepad);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SDL_GamepadConnected(nint gamepad);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint SDL_GetGamepadID(nint gamepad);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_GetGamepadName(nint gamepad);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetGamepadType(nint gamepad);

    /// <summary>SDL_GamepadButtonLabel: 0 unknown, 1 A, 2 B, 3 X, 4 Y, 5 Cross, 6 Circle, 7 Square, 8 Triangle.</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetGamepadButtonLabel(nint gamepad, int button);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SDL_GetGamepadButton(nint gamepad, int button);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern short SDL_GetGamepadAxis(nint gamepad, int axis);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SDL_PollEvent(out SDL_Event e);

    public static string GetError() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "";

    public static string VersionString()
    {
        int v = SDL_GetVersion();
        return $"{v / 1000000}.{v / 1000 % 1000}.{v % 1000}";
    }
}
