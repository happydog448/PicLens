using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class RecordedInput : NativeWindow,IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Device
    {
        public ushort Page,Usage;
        public uint Flags;
        public IntPtr Window;
    }

    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr handle,uint command,[Out] byte[] data,ref uint size,uint headerSize);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    const uint InputSink=0x100,Remove=1,ReadInput=0x10000003;
    static readonly int HeaderSize=8+2*IntPtr.Size;
    static readonly uint DeviceSize=(uint)Marshal.SizeOf(typeof(Device));
    readonly byte[] packet=new byte[HeaderSize+24];
    readonly object gate=new object();
    volatile bool active;
    string keyboard="",mouse="";
    long keyUntil,mouseUntil;

    internal RecordedInput()
    {
        CreateHandle(new CreateParams {Parent=new IntPtr(-3)}); // HWND_MESSAGE
        if(RegisterRawInputDevices(Devices(InputSink,Handle),2,DeviceSize))return;
        int code=Marshal.GetLastWin32Error();
        DestroyHandle();
        throw new InvalidOperationException("无法开启按键与鼠标提示。"+new Win32Exception(code).Message);
    }

    static Device[] Devices(uint flags,IntPtr window)
    {
        return new[]{new Device{Page=1,Usage=2,Flags=flags,Window=window},
            new Device{Page=1,Usage=6,Flags=flags,Window=window}};
    }

    internal void SetActive(bool value)
    {
        lock(gate){
            if(active==value)return;
            active=value;
            keyboard=mouse="";
            keyUntil=mouseUntil=0;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if(message.Msg==0x00ff && active)ReadEvent(message.LParam); // WM_INPUT
        base.WndProc(ref message);
    }

    void ReadEvent(IntPtr handle)
    {
        uint size=(uint)packet.Length;
        uint read=GetRawInputData(handle,ReadInput,packet,ref size,(uint)HeaderSize);
        if(read==uint.MaxValue || read<HeaderSize+16)return;
        uint type=BitConverter.ToUInt32(packet,0);
        if(type==1){
            ushort flags=BitConverter.ToUInt16(packet,HeaderSize+2);
            var key=(Keys)BitConverter.ToUInt16(packet,HeaderSize+6);
            if((flags&1)==0 && key!=Keys.None && key!=(Keys)255)ShowKey(key);
        }else if(type==0)ShowClick(BitConverter.ToUInt16(packet,HeaderSize+4));
    }

    static bool Down(Keys key){return (GetAsyncKeyState((int)key)&0x8000)!=0;}
    static string ModifierName(Keys key)
    {
        switch(key){
            case Keys.ControlKey: case Keys.LControlKey: case Keys.RControlKey: return "Ctrl";
            case Keys.Menu: case Keys.LMenu: case Keys.RMenu: return "Alt";
            case Keys.ShiftKey: case Keys.LShiftKey: case Keys.RShiftKey: return "Shift";
            case Keys.LWin: case Keys.RWin: return "Win";
            default: return "";
        }
    }

    static string KeyName(Keys key)
    {
        switch(key){
            case Keys.Return: return "Enter";
            case Keys.Escape: return "Esc";
            case Keys.Back: return "Backspace";
            case Keys.OemMinus: return "−";
            case Keys.Oemplus: return "+";
            case Keys.Oemcomma: return ",";
            case Keys.OemPeriod: return ".";
            case Keys.Space: return "空格";
            default: return Shortcuts.Label(key);
        }
    }

    void ShowKey(Keys key)
    {
        string modifier=ModifierName(key);
        string text="";
        if(Down(Keys.ControlKey) || modifier=="Ctrl")text+="Ctrl + ";
        if(Down(Keys.Menu) || modifier=="Alt")text+="Alt + ";
        if(Down(Keys.ShiftKey) || modifier=="Shift")text+="Shift + ";
        if(Down(Keys.LWin) || Down(Keys.RWin) || modifier=="Win")text+="Win + ";
        if(modifier.Length==0)text+=KeyName(key);
        else text=text.TrimEnd(' ','+');
        lock(gate){
            if(!active)return;
            keyboard=text;
            keyUntil=RecordingSession.ClockTicks()+14000000;
        }
    }

    void ShowClick(ushort buttons)
    {
        string text=(buttons&1)!=0?"鼠标左键":(buttons&4)!=0?"鼠标右键":(buttons&16)!=0?"鼠标中键":
            (buttons&64)!=0?"鼠标侧键 1":(buttons&256)!=0?"鼠标侧键 2":"";
        if(text.Length==0)return;
        lock(gate){
            if(!active)return;
            mouse=text;
            mouseUntil=RecordingSession.ClockTicks()+11000000;
        }
    }

    internal void Draw(Graphics graphics,Size frame)
    {
        string keys,click;
        lock(gate){
            if(!active)return;
            long now=RecordingSession.ClockTicks();
            keys=now<keyUntil?keyboard:"";
            click=now<mouseUntil?mouse:"";
        }
        if((keys.Length==0 && click.Length==0) || frame.Width<48 || frame.Height<32)return;
        float fontSize=Math.Max(9,Math.Min(frame.Height/43f,frame.Width/16f));
        float margin=Math.Max(3,frame.Height*.027f),height=fontSize*1.7f;
        float y=frame.Height-margin-height;
        var state=graphics.Save();
        graphics.SmoothingMode=SmoothingMode.AntiAlias;
        if(click.Length>0){DrawBadge(graphics,frame.Width,margin,y,height,fontSize,click,Studio.ChineseFamily);y-=height+margin*.35f;}
        if(keys.Length>0)DrawBadge(graphics,frame.Width,margin,y,height,fontSize,keys,
            keys.IndexOf("空格",StringComparison.Ordinal)>=0?Studio.ChineseFamily:Studio.LatinFamily);
        graphics.Restore(state);
    }

    static void DrawBadge(Graphics graphics,int width,float margin,float y,float height,float fontSize,string text,string family)
    {
        if(y<0)return;
        using(var font=new Font(family,fontSize,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var format=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter}){
            float badgeWidth=Math.Min(width-2*margin,graphics.MeasureString(text,font).Width+fontSize*1.15f);
            if(badgeWidth<1)return;
            var box=new RectangleF(width-margin-badgeWidth,y,badgeWidth,height);
            using(var shape=Skin.Round(box,height*.29f))
            using(var fill=new SolidBrush(Color.FromArgb(225,Skin.Graphite)))
            using(var outline=new Pen(Color.FromArgb(126,Skin.Highlight),Math.Max(1,height*.025f))){
                graphics.FillPath(fill,shape);
                graphics.DrawPath(outline,shape);
            }
            graphics.DrawString(text,font,Brushes.White,box,format);
        }
    }

    public void Dispose()
    {
        SetActive(false);
        if(Handle==IntPtr.Zero)return;
        RegisterRawInputDevices(Devices(Remove,IntPtr.Zero),2,DeviceSize);
        DestroyHandle();
    }
}
