using System.Diagnostics;
using System.Runtime.InteropServices;
using DualStick.Core;

namespace DualStick.Windows;

internal sealed record DeviceSample(InputFrame Frame, string Device, string ScanDescription, long TimestampMs,
    int? DetectedCount = null, double? LeftTrigger = null, double? RightTrigger = null, PadDevice? Active = null,
    IReadOnlyList<PadDevice>? Devices = null)
{
    public string Diagnostic => LeftTrigger is {} zl && RightTrigger is {} zr
        ? $"ZL {zl:F2}  ZR {zr:F2}  |  {ScanDescription}" : ScanDescription;
}
internal sealed class SdlInput : IDisposable
{
    private nint gamepad;
    private readonly nint eventBuffer = Marshal.AllocHGlobal(128);
    private long nextScan;
    private PadDevice? active;
    private IReadOnlyList<PadDevice> devices=[];
    private uint? lastRequest;
    private uint[] previousIds=[];
    private int lastTransport=-1;
    private static readonly string[] ButtonIds=["B","A","Y","X","Minus","Home","Plus","LS","RS","L","R","Up","Down","Left","Right","Capture"];
    private int detectedCount;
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
    public DeviceSample Read(uint? requested = null)
    {
        while (SDL_PollEvent(eventBuffer)) { }
        bool lost=gamepad!=0 && !SDL_GamepadConnected(gamepad);
        if (lost || requested!=lastRequest || Now>=nextScan)
        {
            Scan(requested,lost);
            nextScan=Now+1000; lastRequest=requested;
        }
        if (gamepad==0) return new(new(0,0,0,0,new HashSet<string>(),Connected:false),device,diagnostic,Now,detectedCount,Devices:devices);
        double Axis(int index) { var v = SDL_GetGamepadAxis(gamepad,index); return v < 0 ? v / 32768.0 : v / 32767.0; }
        var buttons = new HashSet<string>(StringComparer.Ordinal);
        for (int i=0;i<ButtonIds.Length;i++) if(SDL_GetGamepadButton(gamepad,i)) buttons.Add(ButtonIds[i]);
        if(active!.Model.PlayStation && SDL_GetGamepadButton(gamepad,20)) buttons.Add("Touchpad");
        if(active.Model.Family==PadFamily.DualSenseEdge)
        {
            if(SDL_GetGamepadButton(gamepad,18)) buttons.Add("FnRight");
            if(SDL_GetGamepadButton(gamepad,19)) buttons.Add("FnLeft");
        }
        var zl=Axis(4); var zr=Axis(5);
        leftTrigger=zl >= (leftTrigger ? 0.30 : 0.55); rightTrigger=zr >= (rightTrigger ? 0.30 : 0.55);
        if (leftTrigger) buttons.Add("ZL"); if (rightTrigger) buttons.Add("ZR");
        return new(new(Axis(0),Axis(1),Axis(2),Axis(3),buttons),device,diagnostic,Now,detectedCount,zl,zr,active,devices);
    }
    private void Scan(uint? requested,bool lost)
    {
        var ids=SDL_GetGamepads(out var count);
        var found=new List<string>(); var candidates=new List<PadDevice>();
        try
        {
            var currentIds=new uint[count];
            for(int i=0;i<count;i++) currentIds[i]=unchecked((uint)Marshal.ReadInt32(ids,i*4));
            int transport=gamepad==0?-1:SDL_GetGamepadConnectionState(gamepad);
            if(!lost && gamepad!=0 && lastRequest==requested && previousIds.SequenceEqual(currentIds) && transport==lastTransport) return;
            previousIds=currentIds;
            for(int i=0;i<count;i++)
            {
                var id=currentIds[i];
                var pad=SDL_OpenGamepad(id);
                if(pad==0) { found.Add("Open失敗："+Error()); continue; }
                try
                {
                    string name=Marshal.PtrToStringUTF8(SDL_GetGamepadName(pad)) ?? "Gamepad";
                    var vendor=SDL_GetGamepadVendor(pad);var product=SDL_GetGamepadProduct(pad);
                    int type=SDL_GetRealGamepadType(pad);
                    if(type<=1) type=SDL_GetGamepadType(pad);
                    if(type==1 && !Enumerable.Range(0,4).All(axis=>SDL_GamepadHasAxis(pad,axis))) type=0;
                    var model=PadModel.Identify(type,vendor,product,SDL_GamepadHasButton(pad,15),name);
                    var connection=UsbConnection.Detect(Marshal.PtrToStringUTF8(SDL_GetGamepadPath(pad)),SDL_GetGamepadConnectionState(pad));
                    found.Add($"{name} VID:{vendor:X4} PID:{product:X4} {connection??"無線／不明"}");
                    if(model!=null && connection!=null) candidates.Add(new(id,model,name,connection));
                }
                finally { SDL_CloseGamepad(pad); }
            }
        }
        finally { SDL_free(ids); }
        if(!devices.SequenceEqual(candidates)) devices=candidates.ToArray();
        detectedCount=count;diagnostic=count==0?"SDL認識：0台":string.Join(" / ",found);
        var chosen=ChooseDevice(candidates,requested,active?.Id);
        if(lost || chosen?.Id!=active?.Id || (chosen!=null && gamepad==0))
        {
            if(gamepad!=0) SDL_CloseGamepad(gamepad);
            gamepad=chosen==null?0:SDL_OpenGamepad(chosen.Id);
            leftTrigger=rightTrigger=false;
        }
        active=gamepad==0?null:chosen;
        lastTransport=gamepad==0?-1:SDL_GetGamepadConnectionState(gamepad);
        device=active!=null?$"{active.Name} / {active.Connection}":candidates.Count>1?"接続詳細からコントローラーを選択":"USBコントローラー未接続";
    }
    internal static PadDevice? ChooseDevice(IReadOnlyList<PadDevice> devices,uint? requested,uint? current) =>
        devices.FirstOrDefault(d=>d.Id==requested) ?? devices.FirstOrDefault(d=>d.Id==current)
        ?? (devices.Count==1?devices[0]:null);
    public void Dispose()
    {
        if (gamepad!=0) SDL_CloseGamepad(gamepad);
        SDL_Quit(); Marshal.FreeHGlobal(eventBuffer);
    }
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern int SDL_GetRealGamepadType(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern int SDL_GetGamepadType(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GamepadHasAxis(nint pad,int axis);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] private static extern nint SDL_GetGamepadPath(nint pad);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] [return:MarshalAs(UnmanagedType.I1)] private static extern bool SDL_GamepadHasButton(nint pad,int button);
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
