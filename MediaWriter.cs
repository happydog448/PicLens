using System;
using System.Runtime.InteropServices;

internal sealed class MediaWriter : IDisposable
{
    const string BaseFormat = "-0000-0010-8000-00aa00389b71";
    static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid Video = new Guid("73646976"+BaseFormat), Audio = new Guid("73647561"+BaseFormat);
    static readonly Guid Nv12 = new Guid("3231564e"+BaseFormat), H264 = new Guid("34363248"+BaseFormat);
    static readonly Guid Pcm = new Guid("00000001"+BaseFormat), Aac = new Guid("00001610"+BaseFormat);
    static readonly Guid Size = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
    static readonly Guid Rate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    static readonly Guid Aspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    static readonly Guid Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    static readonly Guid Bitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    static readonly Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    static readonly Guid SamplesPerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    static readonly Guid BytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    static readonly Guid BlockAlign = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
    static readonly Guid BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    [DllImport("mfplat.dll")] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(int size,out IntPtr buffer);
    [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfreadwrite.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int MFCreateSinkWriterFromURL(string path,IntPtr stream,IntPtr attributes,out IntPtr writer);

    // Slots include the three IUnknown methods and follow the native Windows interface layout.
    enum Attributes { SetUInt32=21, SetUInt64=22, SetGuid=24 }
    enum Sink { AddStream=3, SetInputType=4, Begin=5, WriteSample=6, Finalize=11 }
    enum Sample { SetTime=36, SetDuration=38, AddBuffer=42 }
    enum Buffer { Lock=3, Unlock=4, SetLength=6 }
    delegate int Call0(IntPtr obj);
    delegate int CallInt(IntPtr obj,int value);
    delegate int CallLong(IntPtr obj,long value);
    delegate int CallPtr(IntPtr obj,IntPtr value);
    delegate int CallIndexed(IntPtr obj,int index,IntPtr value);
    delegate int CallInput(IntPtr obj,int index,IntPtr type,IntPtr attributes);
    delegate int AddStream(IntPtr obj,IntPtr type,out int index);
    delegate int LockBuffer(IntPtr obj,out IntPtr data,IntPtr max,IntPtr length);
    delegate int SetInt(IntPtr obj,ref Guid key,int value);
    delegate int SetLong(IntPtr obj,ref Guid key,long value);
    delegate int SetGuid(IntPtr obj,ref Guid key,ref Guid value);

    IntPtr sink;
    bool started;
    int videoStream, audioStream;
    internal bool HasVideo {get;private set;}

    static T Method<T>(IntPtr obj, int slot) where T:class
    {
        IntPtr vtable = Marshal.ReadIntPtr(obj);
        return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable,slot*IntPtr.Size),typeof(T)) as T;
    }
    internal static void Check(int result)
    {
        if(result<0) Marshal.ThrowExceptionForHR(result);
    }
    static void Set(IntPtr type,Guid key,int value)
    {
        Check(Method<SetInt>(type,(int)Attributes.SetUInt32)(type,ref key,value));
    }
    static void Set(IntPtr type,Guid key,int first,int second)
    {
        Check(Method<SetLong>(type,(int)Attributes.SetUInt64)(type,ref key,((long)first<<32)|(uint)second));
    }
    static void Set(IntPtr type,Guid key,Guid value)
    {
        Check(Method<SetGuid>(type,(int)Attributes.SetGuid)(type,ref key,ref value));
    }
    internal MediaWriter(string path,int width,int height,int fps,bool audio)
    {
        try{
            Check(MFStartup(0x20070,0));
            started=true;
            Check(MFCreateSinkWriterFromURL(path,IntPtr.Zero,IntPtr.Zero,out sink));
            int bitrate=Math.Max(900000,width*height*fps/8);
            videoStream=AddTypes(
                output=>{SetVideo(output,H264,width,height,fps);Set(output,Bitrate,bitrate);},
                input=>SetVideo(input,Nv12,width,height,fps));
            if(audio)audioStream=AddTypes(
                output=>{SetAudio(output,Aac);Set(output,BytesPerSecond,16000);},
                input=>{SetAudio(input,Pcm);Set(input,BytesPerSecond,AudioInput.SampleRate*4);Set(input,BlockAlign,4);});
            Check(Method<Call0>(sink,(int)Sink.Begin)(sink));
        }catch{Dispose();throw;}
    }
    static void SetVideo(IntPtr type,Guid format,int width,int height,int fps)
    {
        Set(type,Major,Video);Set(type,Subtype,format);Set(type,Size,width,height);
        Set(type,Rate,fps,1);Set(type,Aspect,1,1);Set(type,Interlace,2);
    }
    static void SetAudio(IntPtr type,Guid format)
    {
        Set(type,Major,Audio);Set(type,Subtype,format);
        Set(type,Channels,2);Set(type,SamplesPerSecond,AudioInput.SampleRate);Set(type,BitsPerSample,16);
    }
    int AddTypes(Action<IntPtr> setOutput,Action<IntPtr> setInput)
    {
        IntPtr output=IntPtr.Zero,input=IntPtr.Zero;
        try{
            Check(MFCreateMediaType(out output));setOutput(output);
            int index;
            Check(Method<AddStream>(sink,(int)Sink.AddStream)(sink,output,out index));
            Check(MFCreateMediaType(out input));setInput(input);
            Check(Method<CallInput>(sink,(int)Sink.SetInputType)(sink,index,input,IntPtr.Zero));
            return index;
        }finally{
            if(input!=IntPtr.Zero)Marshal.Release(input);
            if(output!=IntPtr.Zero)Marshal.Release(output);
        }
    }
    internal void WriteVideo(byte[] data,long time,long duration){Write(videoStream,data,data.Length,time,duration);HasVideo=true;}
    internal void WriteAudio(byte[] data,int length,long time,long duration){Write(audioStream,data,length,time,duration);}
    void Write(int stream,byte[] data,int length,long time,long duration)
    {
        IntPtr buffer=IntPtr.Zero,sample=IntPtr.Zero;
        try{
            Check(MFCreateMemoryBuffer(length,out buffer));
            IntPtr ptr;
            Check(Method<LockBuffer>(buffer,(int)Buffer.Lock)(buffer,out ptr,IntPtr.Zero,IntPtr.Zero));
            try{Marshal.Copy(data,0,ptr,length);}
            finally{Check(Method<Call0>(buffer,(int)Buffer.Unlock)(buffer));}
            Check(Method<CallInt>(buffer,(int)Buffer.SetLength)(buffer,length));
            Check(MFCreateSample(out sample));
            Check(Method<CallPtr>(sample,(int)Sample.AddBuffer)(sample,buffer));
            Check(Method<CallLong>(sample,(int)Sample.SetTime)(sample,time));
            Check(Method<CallLong>(sample,(int)Sample.SetDuration)(sample,duration));
            Check(Method<CallIndexed>(sink,(int)Sink.WriteSample)(sink,stream,sample));
        }finally{
            if(sample!=IntPtr.Zero)Marshal.Release(sample);
            if(buffer!=IntPtr.Zero)Marshal.Release(buffer);
        }
    }
    internal void Finish(){Check(Method<Call0>(sink,(int)Sink.Finalize)(sink));}
    public void Dispose()
    {
        if(sink!=IntPtr.Zero){Marshal.Release(sink);sink=IntPtr.Zero;}
        if(started){MFShutdown();started=false;}
    }
}
