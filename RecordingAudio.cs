using System;
using System.Runtime.InteropServices;

internal sealed class AudioInput : IDisposable
{
    internal const int SampleRate=48000;
    const int AutoConvertPcm=unchecked((int)0x80000000), Loopback=0x00020000;

    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct WaveFormat
    {
        public short Tag, Channels;
        public int SamplesPerSecond, BytesPerSecond;
        public short BlockAlign, BitsPerSample, ExtraSize;
    }
    [ComImport,Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
    class DeviceEnumerator {}
    [ComImport,Guid("a95664d2-9614-4f35-a746-de8db63617e6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
    }
    [ComImport,Guid("d666063f-1587-4e43-81f1-b948e807363f"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate(ref Guid iid,int context,IntPtr activation,[MarshalAs(UnmanagedType.IUnknown)] out object client);
    }
    [ComImport,Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        void Initialize(int mode,int flags,long duration,long periodicity,ref WaveFormat format,IntPtr session);
        void GetBufferSize();
        void GetStreamLatency();
        void GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat();
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle();
        void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object capture);
    }
    [ComImport,Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICapture
    {
        void GetBuffer(out IntPtr buffer,out int frames,out int flags,out ulong devicePosition,out long timestamp);
        void ReleaseBuffer(int frames);
        void GetNextPacketSize(out int frames);
    }

    IAudioClient client;
    ICapture capture;
    short[] samples=new short[2048];
    bool running;
    readonly string name;

    internal AudioInput(bool speakers)
    {
        name=speakers?"系统声音":"麦克风";
        IDevices enumerator=null;
        IDevice endpoint=null;
        try{
            enumerator=(IDevices)new DeviceEnumerator();
            enumerator.GetDefaultAudioEndpoint(speakers?0:1,1,out endpoint);
            object native;
            var iid=typeof(IAudioClient).GUID;
            endpoint.Activate(ref iid,23,IntPtr.Zero,out native);
            client=(IAudioClient)native;
            var format=new WaveFormat {Tag=1,Channels=2,SamplesPerSecond=SampleRate,BytesPerSecond=SampleRate*4,BlockAlign=4,BitsPerSample=16};
            client.Initialize(0,AutoConvertPcm|0x08000000|(speakers?Loopback:0),10000000,0,ref format,IntPtr.Zero);
            iid=typeof(ICapture).GUID;
            client.GetService(ref iid,out native);
            capture=(ICapture)native;
        }catch(Exception ex){
            Dispose();throw new InvalidOperationException("无法打开"+name+"。请检查 Windows 默认音频设备和权限。",ex);
        }finally{
            if(endpoint!=null)Marshal.ReleaseComObject(endpoint);
            if(enumerator!=null)Marshal.ReleaseComObject(enumerator);
        }
    }
    internal void Start()
    {
        try{client.Start();running=true;}
        catch(Exception ex){throw new InvalidOperationException("无法启动"+name+"录制。",ex);}
    }
    internal void Pause(){client.Stop();running=false;client.Reset();}
    internal void Read(Action<short[],int,long> receive)
    {
        int available;
        capture.GetNextPacketSize(out available);
        while(available>0){
            IntPtr data;
            int frames,flags;
            ulong position;
            long ticks;
            capture.GetBuffer(out data,out frames,out flags,out position,out ticks);
            if(frames==0)break;
            try{
                if((flags&2)==0){
                    if(samples.Length<frames*2)samples=new short[frames*2];
                    Marshal.Copy(data,samples,0,frames*2);
                    if((flags&4)!=0)ticks=RecordingSession.ClockTicks()-frames*10000000L/SampleRate;
                    receive(samples,frames,ticks);
                }
            }finally{capture.ReleaseBuffer(frames);}
            capture.GetNextPacketSize(out available);
        }
    }
    public void Dispose(){
        if(running)try{client.Stop();}catch(COMException){}
        if(capture!=null){Marshal.ReleaseComObject(capture);capture=null;}
        if(client!=null){Marshal.ReleaseComObject(client);client=null;}
    }
}

internal sealed class AudioMix
{
    const long TicksPerSecond=10000000;
    const int Rate=AudioInput.SampleRate, Block=1024, Capacity=Rate*3;
    readonly int[] queue=new int[Capacity*2];
    readonly byte[] pcm=new byte[Block*4];
    long written;
    internal void Add(short[] samples,int frames,long ticks)
    {
        long first=ticks*Rate/TicksPerSecond;
        int start=(int)Math.Min(frames,Math.Max(0,written-first));
        int end=(int)Math.Min(frames,written+Capacity-first);
        for(int i=start;i<end;i++){
            int j=(int)((first+i)%Capacity)*2;
            queue[j]+=samples[2*i];queue[j+1]+=samples[2*i+1];
        }
    }
    internal void Flush(MediaWriter writer,long until,bool finish)
    {
        long limit=until*Rate/TicksPerSecond;
        while(limit-written>=Block || (finish && limit>written)){
            int count=(int)Math.Min(Block,limit-written);
            for(int i=0;i<count*2;i++){
                int j=(int)((written*2+i)%queue.Length);
                int value=Math.Max(short.MinValue,Math.Min(short.MaxValue,queue[j]));
                pcm[i*2]=(byte)value;pcm[i*2+1]=(byte)(value>>8);queue[j]=0;
            }
            long stamp=written*TicksPerSecond/Rate;
            writer.WriteAudio(pcm,count*4,stamp,(written+count)*TicksPerSecond/Rate-stamp);
            written+=count;
        }
    }
    internal void DiscardTail(){Array.Clear(queue,0,queue.Length);}
}
