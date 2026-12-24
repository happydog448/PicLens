using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class RecordingOptions
{
    public string Folder {get;set;}
    public string Display {get;set;}
    public bool Region {get;set;}
    public bool Microphone {get;set;}
    public bool Speakers {get;set;}
    public bool Cursor {get;set;}
    public bool ShowInput {get;set;}
    public bool Countdown {get;set;}
    public int Fps {get;set;}
    public int Height {get;set;}
    static string SettingsPath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PicLens","recording.json");}}
    public RecordingOptions(){
        Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos,Environment.SpecialFolderOption.DoNotVerify),"PicLens");
        Cursor=true;Countdown=true;Fps=30;Height=1080;
    }
    internal static RecordingOptions Load(){return Load(SettingsPath);}
    internal static RecordingOptions Load(string path){
        try{
            var settings=new JavaScriptSerializer().Deserialize<RecordingOptions>(File.ReadAllText(path));
            if(settings!=null && !string.IsNullOrWhiteSpace(settings.Folder) &&
               (settings.Fps==15 || settings.Fps==30 || settings.Fps==60) &&
               (settings.Height==720 || settings.Height==1080 || settings.Height==2160))return settings;
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        return new RecordingOptions();
    }
    internal void Save(){Save(SettingsPath);}
    internal void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

internal sealed class RecordingSession
{
    const long TicksPerSecond=10000000;
    readonly Rectangle region;
    readonly RecordingOptions options;
    readonly RecordedInput recordedInput;
    volatile bool stopping, paused;
    long elapsed;
    internal bool Paused {get{return paused;}}
    internal bool Stopping {get{return stopping;}}
    internal TimeSpan Elapsed {get{return TimeSpan.FromTicks(Interlocked.Read(ref elapsed));}}
    internal RecordingSession(Rectangle bounds,RecordingOptions settings,RecordedInput input){region=bounds;options=settings;recordedInput=input;}
    internal Task<string> Start(){return Task.Run(()=>Record());}
    internal void TogglePause()
    {
        if(stopping)return;
        paused=!paused;
        if(paused && recordedInput!=null)recordedInput.SetActive(false);
    }
    internal void Stop(){stopping=true;if(recordedInput!=null)recordedInput.SetActive(false);}
    internal static long ClockTicks(){return (long)(Stopwatch.GetTimestamp()*(10000000.0/Stopwatch.Frequency));}

    string Record()
    {
        Directory.CreateDirectory(options.Folder);
        string name="录像-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
        string file=Path.Combine(options.Folder,name+".mp4"), temp=Path.Combine(options.Folder,name+".录制中.mp4");
        var size=FrameSize(region.Size,options.Height);
        Exception interrupted=null;
        bool finalized=false;
        try{
            using(var mic=options.Microphone?new AudioInput(false):null)
            using(var speakers=options.Speakers?new AudioInput(true):null)
            using(var pixels=new DesktopFrames(region,size,options.Cursor))
            using(var writer=new MediaWriter(temp,size.Width,size.Height,options.Fps,mic!=null||speakers!=null)){
                try{Capture(writer,pixels,mic,speakers);}
                catch(Exception ex){
                    if(!writer.HasVideo)throw;
                    interrupted=ex;
                }finally{if(recordedInput!=null)recordedInput.SetActive(false);}
                if(!writer.HasVideo)return null;
                writer.Finish();
                finalized=true;
            }
            File.Move(temp,file);
            if(interrupted!=null)throw new InvalidOperationException("录像提前结束，已保存可恢复的部分："+Environment.NewLine+file+Environment.NewLine+interrupted.Message,interrupted);
            return file;
        }catch(DllNotFoundException ex){
            throw new InvalidOperationException("当前 Windows 缺少录制所需的媒体组件。",ex);
        }finally{
            if(!finalized && File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    static Size FrameSize(Size source,int height){
        int width=height*16/9;
        double scale=Math.Min(1.0,Math.Min((double)width/source.Width,(double)height/source.Height));
        return new Size(Math.Max(16,((int)(source.Width*scale))&~1),Math.Max(16,((int)(source.Height*scale))&~1));
    }
    void Capture(MediaWriter writer,DesktopFrames pixels,AudioInput mic,AudioInput speakers)
    {
        AudioMix mix=mic!=null||speakers!=null?new AudioMix():null;
        long total=0,begin=0,lastVideo=-1,nextFrame=0;
        long step=TicksPerSecond/options.Fps;
        bool running=false;
        int frames=0;
        while(true){
            if(stopping || paused){
                if(running){
                    long until=total+Math.Max(0,ClockTicks()-begin);
                    if(mix!=null){
                        Drain(mic,speakers,mix,total-begin);
                        mix.Flush(writer,until,true);mix.DiscardTail();
                        if(mic!=null)mic.Pause();
                        if(speakers!=null)speakers.Pause();
                    }
                    total=until;
                    Interlocked.Exchange(ref elapsed,total);
                    running=false;
                }
                if(stopping)break;
                Thread.Sleep(12);
                continue;
            }
            if(!running){
                begin=ClockTicks();
                if(mic!=null)mic.Start();
                if(speakers!=null)speakers.Start();
                nextFrame=total;
                running=true;
            }
            long now=total+ClockTicks()-begin;
            if(mix!=null){
                Drain(mic,speakers,mix,total-begin);
                mix.Flush(writer,now-1500000,false);
            }
            if(now>=nextFrame){
                if(recordedInput!=null)recordedInput.SetActive(!paused && !stopping);
                pixels.Read(recordedInput);
                long time=frames==0?0:Math.Max(lastVideo+1,now);
                writer.WriteVideo(pixels.Bytes,time,step);
                frames++;
                lastVideo=time;
                nextFrame=now-nextFrame>=step?now+step:nextFrame+step;
            }
            Interlocked.Exchange(ref elapsed,now);
            Thread.Sleep(3);
        }
    }
    static void Drain(AudioInput mic,AudioInput speakers,AudioMix mix,long offset){
        Action<short[],int,long> receive=(data,frames,time)=>mix.Add(data,frames,time+offset);
        if(mic!=null)mic.Read(receive);
        if(speakers!=null)speakers.Read(receive);
    }
}

internal sealed class DesktopFrames : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo { public int Size,Flags; public IntPtr Cursor; public Point Position; }
    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo {public int Icon;public uint X,Y;public IntPtr Mask,Color;}
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr handle,out IconInfo info);
    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int w,int h,int step,IntPtr brush,uint flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]
    static extern bool BitBlt(IntPtr destination,int x,int y,int width,int height,IntPtr source,int sourceX,int sourceY,uint operation);

    readonly Rectangle region;
    readonly bool cursor;
    readonly Bitmap capture,output;
    readonly Graphics captureGraphics,scaleGraphics;
    internal readonly byte[] Bytes;
    internal DesktopFrames(Rectangle bounds,Size size,bool includeCursor){
        region=bounds;cursor=includeCursor;
        try{
            capture=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb);
            captureGraphics=Graphics.FromImage(capture);
            if(capture.Size==size)output=capture;
            else{
                output=new Bitmap(size.Width,size.Height,PixelFormat.Format32bppRgb);
                scaleGraphics=Graphics.FromImage(output);
                scaleGraphics.InterpolationMode=InterpolationMode.Bilinear;
                scaleGraphics.PixelOffsetMode=PixelOffsetMode.Half;
            }
            Bytes=new byte[size.Width*size.Height*3/2];
        }catch{Dispose();throw;}
    }
    internal static void CopyDesktop(Graphics destination,Rectangle region){
        IntPtr desktop=GetDC(IntPtr.Zero);
        if(desktop==IntPtr.Zero)throw new InvalidOperationException("无法读取当前桌面。");
        try{
            IntPtr target=destination.GetHdc();
            try{
                const uint SourceCopy=0x00cc0020,CaptureLayered=0x40000000;
                if(!BitBlt(target,0,0,region.Width,region.Height,desktop,region.Left,region.Top,SourceCopy|CaptureLayered))
                    throw new System.ComponentModel.Win32Exception();
            }finally{destination.ReleaseHdc(target);}
        }finally{ReleaseDC(IntPtr.Zero,desktop);}
    }
    internal void Read(RecordedInput input){
        CopyDesktop(captureGraphics,region);
        if(cursor)DrawCursor();
        if(scaleGraphics!=null)scaleGraphics.DrawImage(capture,new Rectangle(Point.Empty,output.Size),new Rectangle(Point.Empty,capture.Size),GraphicsUnit.Pixel);
        if(input!=null)input.Draw(scaleGraphics??captureGraphics,output.Size);
        var data=output.LockBits(new Rectangle(Point.Empty,output.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try{ConvertToNv12(data,output.Width,output.Height,Bytes);}
        finally{output.UnlockBits(data);}
    }
    void DrawCursor(){
        var cursor=new CursorInfo {Size=Marshal.SizeOf(typeof(CursorInfo))};
        IconInfo icon;
        if(!GetCursorInfo(ref cursor) || (cursor.Flags&1)==0 || !region.Contains(cursor.Position) || !GetIconInfo(cursor.Cursor,out icon))return;
        try{
            var dc=captureGraphics.GetHdc();
            try{DrawIconEx(dc,cursor.Position.X-region.X-(int)icon.X,cursor.Position.Y-region.Y-(int)icon.Y,cursor.Cursor,0,0,0,IntPtr.Zero,3);}
            finally{captureGraphics.ReleaseHdc(dc);}
        }finally{
            if(icon.Mask!=IntPtr.Zero)DeleteObject(icon.Mask);
            if(icon.Color!=IntPtr.Zero)DeleteObject(icon.Color);
        }
    }
    // NV12 stores one luma byte per pixel and one interleaved U/V pair per 2x2 block.
    internal static unsafe void ConvertToNv12(BitmapData data,int width,int height,byte[] output){
        fixed(byte* destination=output){
            for(int y=0;y<height;y+=2){
                byte* top=(byte*)data.Scan0+y*data.Stride, bottom=top+data.Stride;
                byte* luma=destination+y*width, chroma=destination+width*height+(y/2)*width;
                for(int x=0;x<width;x+=2){
                    int b=top[0]+top[4]+bottom[0]+bottom[4],g=top[1]+top[5]+bottom[1]+bottom[5],r=top[2]+top[6]+bottom[2]+bottom[6];
                    luma[x]=Y(top);luma[x+1]=Y(top+4);
                    luma[width+x]=Y(bottom);luma[width+x+1]=Y(bottom+4);
                    chroma[x]=(byte)(((-38*r-74*g+112*b+512)>>10)+128);
                    chroma[x+1]=(byte)(((112*r-94*g-18*b+512)>>10)+128);
                    top+=8;bottom+=8;
                }
            }
        }
    }
    static unsafe byte Y(byte* p){return (byte)(((66*p[2]+129*p[1]+25*p[0]+128)>>8)+16);}
    public void Dispose(){
        if(scaleGraphics!=null)scaleGraphics.Dispose();
        if(output!=null && output!=capture)output.Dispose();
        if(captureGraphics!=null)captureGraphics.Dispose();
        if(capture!=null)capture.Dispose();
    }
}
