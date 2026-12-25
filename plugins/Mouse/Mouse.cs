using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Threading;
using System.Text;

class Mouse {
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("setupapi.dll")] static extern IntPtr SetupDiGetClassDevsW(ref Guid g,IntPtr e,IntPtr w,int flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set,IntPtr d,ref Guid g,int i,byte[] data);
    [DllImport("setupapi.dll")] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set,byte[] data,IntPtr detail,int size,out int needed,IntPtr dev);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path,uint access,int share,IntPtr sa,int mode,int flags,IntPtr template);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr p);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p,[Out] ushort[] caps);
    [DllImport("hid.dll")] static extern bool HidD_FlushQueue(SafeFileHandle h);
    [DllImport("kernel32.dll")] static extern bool WriteFile(SafeFileHandle h,byte[] b,int size,out int n,IntPtr ov);
    [DllImport("kernel32.dll")] static extern bool ReadFile(SafeFileHandle h,[Out] byte[] b,int size,out int n,IntPtr ov);

    static string Query() {
        Guid g;
        HidD_GetHidGuid(out g);
        IntPtr set=SetupDiGetClassDevsW(ref g,IntPtr.Zero,IntPtr.Zero,18);
        if(set==new IntPtr(-1)) return null;
        IntPtr detail=Marshal.AllocHGlobal(4096);
        try {
            byte[] data=new byte[32]; data[0]=32; // x64 SP_DEVICE_INTERFACE_DATA
            for(int i=0; SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref g,i,data); i++) {
                int n;
                Marshal.WriteInt32(detail,8);
                if(!SetupDiGetDeviceInterfaceDetailW(set,data,detail,4096,out n,IntPtr.Zero)) continue;
                string path=Marshal.PtrToStringUni(detail+4);
                if(!path.ToLowerInvariant().Contains("#vid_362d&pid_d107&mi_01&col02#")) continue;
                using(var h=CreateFile(path,0xc0000000,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
                    IntPtr p;
                    if(h.IsInvalid || !HidD_GetPreparsedData(h,out p)) continue;
                    ushort[] caps=new ushort[32];
                    try {
                        if(HidP_GetCaps(p,caps)!=0x110000 || caps[0]!=1 || caps[1]!=0xffc1 ||
                           caps[2]!=64 || caps[3]!=64) continue;
                    } finally { HidD_FreePreparsedData(p); }
                    byte[] b=new byte[64]; b[0]=0xb3; b[1]=6;
                    if(!HidD_FlushQueue(h) || !WriteFile(h,b,64,out n,IntPtr.Zero) || n!=64) return null;
                    while(ReadFile(h,b,64,out n,IntPtr.Zero)) {
                        if(n!=64 || b[0]!=0xb4 || b[1]!=6) continue;
                        int level=b[20]&127;
                        if(Environment.GetCommandLineArgs().Length>1)
                            Console.Error.WriteLine("FFC1:1 64/64 B4 06 [20]=0x{0:X2}",b[20]);
                        return level<=100 ? level+"%" : null;
                    }
                }
            }
        } finally { Marshal.FreeHGlobal(detail); SetupDiDestroyDeviceInfoList(set); }
        return null;
    }
    internal static string Format(string value) {
        int level;
        bool low=value!=null && int.TryParse(value.TrimEnd('%'),out level) && level<=20;
        string colors=low?",\"color\":\"#B7181F\",\"darkColor\":\"#FF7272\"":"";
        string tip=value==null?"无法读取电量":"剩余电量 "+value;
        string icon=low?"battery":"mouse";
        string accent=low?"#B7181F":value==null?"#996000":"#1264B0";
        string darkAccent=low?"#FF7272":value==null?"#FFD078":"#99CDFF";
        return "{\"icon\":\"mouse\",\"text\":\""+(value??"?")+"\",\"refresh\":30"+colors+
            ",\"tooltip\":{\"title\":\"无线鼠标\",\"text\":\""+tip+"\",\"icon\":\""+icon+
            "\",\"iconColor\":\""+accent+"\",\"darkIconColor\":\""+darkAccent+"\""+colors+"}}";
    }
    static void Main() {
        Console.OutputEncoding=new UTF8Encoding(false);
        string value=null;
        // Background synchronous HID I/O ends with this single-use process.
        var worker=new Thread(delegate() { try { value=Query(); } catch(Exception) {} });
        worker.IsBackground=true;
        worker.Start();
        Console.WriteLine(Format(worker.Join(1800) ? value : null));
    }
}
