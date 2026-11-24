using System.Diagnostics;
using System.Runtime.InteropServices;
using DualStick.Core;

namespace DualStick.Windows;

internal sealed record DeviceSample(InputFrame Frame, string Device, string Diagnostic, long TimestampMs);
internal sealed class SdlInput : IDisposable
{
    private nint gamepad;
    private readonly nint eventBuffer = Marshal.AllocHGlobal(128);
    private long nextScan;
    private bool leftTrigger, rightTrigger;
    private string device = "USB Pro Controller 未接続", diagnostic = "";
    private const string Dll = "SDL3.dll";
    public static long Now => (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
    public string Version => SDL_GetVersion().ToString();
    public SdlInput()
    {
        SDL_SetMainReady();
        SDL_SetHint("SDL_JOYSTICK_HIDAPI", "1");
        SDL_SetHint("SDL_JOYSTICK_HIDAPI_SWITCH", "1");
        SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        if (!SDL_Init(0x2000)) throw new InvalidOperationException("SDL初期化失敗：" + Error());
    }
    public DeviceSample Read()
    {
        while (SDL_PollEvent(eventBuffer)) { }
        if (gamepad != 0 && !SDL_GamepadConnected(gamepad))
        { SDL_CloseGamepad(gamepad); gamepad=0; nextScan=0; leftTrigger=rightTrigger=false; }
        if (gamepad == 0 && Now >= nextScan) { Scan(); nextScan=Now+1000; }
        if (gamepad == 0) return new(new(0,0,0,0,new HashSet<string>(),Connected:false), device, diagnostic, Now);
        if (SDL_GetGamepadConnectionState(gamepad) != 1)
        {
            device="USB接続を確認できません（無線/不明）";
            SDL_CloseGamepad(gamepad); gamepad=0;
            return new(new(0,0,0,0,new HashSet<string>(),Connected:false),device,diagnostic,Now);
        }
        double Axis(int index) { var v = SDL_GetGamepadAxis(gamepad,index); return v < 0 ? v / 32768.0 : v / 32767.0; }
        var buttons = new HashSet<string>(StringComparer.Ordinal);
        string[] names = ["B","A","Y","X","Minus","Home","Plus","LS","RS","L","R","Up","Down","Left","Right","Capture"];
        for (int i=0; i<names.Length; i++) if (SDL_GetGamepadButton(gamepad,i)) buttons.Add(names[i]);
        var zl=Axis(4); var zr=Axis(5);
        leftTrigger=zl >= (leftTrigger ? 0.30 : 0.55); rightTrigger=zr >= (rightTrigger ? 0.30 : 0.55);
        if (leftTrigger) buttons.Add("ZL"); if (rightTrigger) buttons.Add("ZR");
        return new(new(Axis(0),Axis(1),Axis(2),Axis(3),buttons),device,$"ZL {zl:F2}  ZR {zr:F2}  |  " + diagnostic,Now);
    }
    private void Scan()
    {
        var ids=SDL_GetGamepads(out var count);
        var eligible=new List<nint>(); var found=new List<string>();
        try
        {
            for (int i=0;i<count;i++)
            {
                var id=unchecked((uint)Marshal.ReadInt32(ids,i*4)); var pad=SDL_OpenGamepad(id);
                if (pad==0) { found.Add("Open失敗："+Error()); continue; }
                var name=Marshal.PtrToStringUTF8(SDL_GetGamepadName(pad)) ?? "Unknown";
                var vendor=SDL_GetGamepadVendor(pad); var product=SDL_GetGamepadProduct(pad); var connection=SDL_GetGamepadConnectionState(pad);
                found.Add($"{name} VID:{vendor:X4} PID:{product:X4} 接続:{connection}");
                if (vendor==0x057e && product==0x2009 && connection==1) eligible.Add(pad); else SDL_CloseGamepad(pad);
            }
        }
        finally { SDL_free(ids); }
        diagnostic=found.Count==0 ? "SDL認識：0台" : string.Join(" / ",found);
        if (eligible.Count==1) { gamepad=eligible[0]; device="Pro Controller / USB"; }
        else
        {
            foreach (var p in eligible) SDL_CloseGamepad(p);
            device=eligible.Count>1 ? "対象パッドが複数あります。1台だけ接続してください" : "USB Pro Controller 未接続";
        }
    }
    public void Dispose()
    {
        if (gamepad!=0) SDL_CloseGamepad(gamepad);
        SDL_Quit(); Marshal.FreeHGlobal(eventBuffer);
    }
    private static string Error() => Marshal.PtrToStringUTF8(SDL_GetError()) ?? "Unknown SDL error";
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern void SDL_SetMainReady();
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name,[MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_Init(uint flags);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern void SDL_Quit();
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern nint SDL_GetError();
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern int SDL_GetVersion();
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_PollEvent(nint ev);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern nint SDL_GetGamepads(out int count);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern void SDL_free(nint ptr);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern nint SDL_OpenGamepad(uint id);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern void SDL_CloseGamepad(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GamepadConnected(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern nint SDL_GetGamepadName(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern ushort SDL_GetGamepadVendor(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern ushort SDL_GetGamepadProduct(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern int SDL_GetGamepadConnectionState(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern short SDL_GetGamepadAxis(nint pad,int axis);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GetGamepadButton(nint pad,int button);
}
