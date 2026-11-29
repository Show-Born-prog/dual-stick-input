using System.Runtime.InteropServices;
using System.Text;

namespace DualStick.Windows;

internal static class UsbConnection
{
    // SDL's Windows backends don't all report a connection state. Walk the HID
    // interface's device tree: a Bluetooth radio itself can have a USB parent.
    internal static string? Detect(string? path, int state)
    {
        if (!string.IsNullOrEmpty(path) && path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            var key = new PropertyKey { Format = new("78c34fc8-104a-4aca-9ea4-524d52996e57"), Id = 256 };
            byte[] bytes = new byte[1024];
            uint size = (uint)bytes.Length;
            if (CM_Get_Device_Interface_PropertyW(path, ref key, out _, bytes, ref size, 0)==0 &&
                CM_Locate_DevNodeW(out var node, Encoding.Unicode.GetString(bytes,0,(int)size).TrimEnd('\0'),0)==0)
            {
                bool usb=false,receiver=false;
                for(int depth=0; depth<24; depth++)
                {
                    var id=new StringBuilder(512);
                    if(CM_Get_Device_IDW(node,id,id.Capacity,0)!=0) break;
                    string instance=id.ToString().ToUpperInvariant();
                    if(instance.StartsWith("BTH",StringComparison.Ordinal) || instance.Contains("BTHENUM")) return null;
                    usb |= instance.StartsWith(@"USB\",StringComparison.Ordinal);
                    receiver |= instance.StartsWith(@"USB\VID_045E&PID_02E6") || instance.StartsWith(@"USB\VID_045E&PID_02FE")
                        || instance.StartsWith(@"USB\VID_045E&PID_0719");
                    if(CM_Get_Parent(out var parent,node,0)!=0) break;
                    node=parent;
                }
                if(receiver || usb && state==2) return "専用レシーバー";
                if(usb) return "USB接続";
            }
        }
        return state==1 ? "USB接続" : null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern int CM_Get_Device_Interface_PropertyW(string path,ref PropertyKey key,out uint type,[Out]byte[] buffer,ref uint size,uint flags);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern int CM_Locate_DevNodeW(out uint node,string instance,uint flags);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern int CM_Get_Device_IDW(uint node,StringBuilder id,int length,uint flags);
    [DllImport("cfgmgr32")] private static extern int CM_Get_Parent(out uint parent,uint child,uint flags);
}
