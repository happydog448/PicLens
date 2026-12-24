using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class RecordingDialog : StudioWindow
{
    readonly ComboBox mode=new LanguageBox(), display=new LanguageBox(), fps=new LanguageBox(), quality=new LanguageBox();
    readonly CheckBox speakers=Option("系统声音（默认输出）"),microphone=Option("麦克风（默认输入）"),
        cursor=Option("录制鼠标指针"),countdown=Option("开始前倒计时 3 秒"),showInput=Option("显示按键与鼠标点击");
    readonly TextBox folder=new TextBox {BorderStyle=BorderStyle.None,BackColor=Skin.Paper,Font=Studio.LatinBody};
    readonly Screen[] screens=Screen.AllScreens;
    readonly Panel viewport=new Panel {AutoScroll=true},footer=new Panel {BackColor=Color.White},edge=new Panel {BackColor=Skin.Line};
    readonly Surface picture=new Surface(),audio=new Surface(),file=new Surface();
    readonly Label title=Studio.Label("屏幕录像",Studio.Title,Skin.Ink),shortcut=Studio.Label("",Studio.Body,Skin.Muted);
    readonly Label[] labels={Studio.Label("录制范围",Studio.Small,Skin.Muted),Studio.Label("显示器",Studio.Small,Skin.Muted),
        Studio.Label("帧率",Studio.Small,Skin.Muted),Studio.Label("分辨率上限",Studio.Small,Skin.Muted)};
    readonly Label[] sections={Studio.Label("录制画面",Studio.Strong,Skin.Ink),Studio.Label("声音与操作",Studio.Strong,Skin.Ink),
        Studio.Label("保存位置",Studio.Strong,Skin.Ink)};
    readonly Label audioHint=Studio.Label("同时录制系统声音和麦克风时，将混合为一条音轨。",Studio.Small,Skin.Muted);
    readonly StudioButton browse=new StudioButton("浏览",ButtonLook.Outline),
        open=new StudioButton("打开目录",ButtonLook.Quiet){Symbol="\uE8B7"},
        close=new StudioButton("取消",ButtonLook.Outline),save=new StudioButton("保存设置",ButtonLook.Outline),
        start=new StudioButton("开始录像",ButtonLook.Primary){Symbol="\uE714"};
    bool ready;
    internal RecordingOptions Options {get;private set;}

    internal RecordingDialog(RecordingOptions settings,string hotkey)
    {
        Text="录像设置 · PicLens";Icon=Icon.ExtractAssociatedIcon(typeof(RecordingDialog).Assembly.Location);
        Font=Studio.Body;ForeColor=Skin.Ink;BackColor=Skin.Paper;
        AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
        MinimizeBox=false;ShowInTaskbar=false;shortcut.Text=hotkey;
        Controls.AddRange(new Control[]{title,shortcut,viewport,footer});
        viewport.Controls.AddRange(sections);viewport.Controls.AddRange(new Control[]{picture,audio,file});
        picture.Controls.AddRange(labels);picture.Controls.AddRange(new Control[]{mode,display,fps,quality});
        audio.Controls.AddRange(new Control[]{speakers,microphone,cursor,countdown,showInput,audioHint});
        file.Controls.AddRange(new Control[]{folder,browse});
        footer.Controls.AddRange(new Control[]{edge,open,close,save,start});
        SetChoices(mode,new[]{"全屏","鼠标框选区域"},settings.Region?1:0);
        int picked=0;
        for(int i=0;i<screens.Length;i++){
            var screen=screens[i];
            display.Items.Add(string.Format("显示器 {0}{1} · {2} × {3}",i+1,screen.Primary?"（主屏）":"",screen.Bounds.Width,screen.Bounds.Height));
            if(screen.DeviceName==settings.Display || (settings.Display==null && screen.Primary))picked=i;
        }
        display.SelectedIndex=picked;display.Enabled=!settings.Region;
        mode.SelectedIndexChanged+=delegate {display.Enabled=mode.SelectedIndex==0;};
        speakers.Checked=settings.Speakers;microphone.Checked=settings.Microphone;
        cursor.Checked=settings.Cursor;countdown.Checked=settings.Countdown;showInput.Checked=settings.ShowInput;
        showInput.AccessibleDescription="把操作提示显示在录像画面的右下角";
        SetChoices(fps,new[]{"15 帧/秒","30 帧/秒","60 帧/秒"},settings.Fps==15?0:settings.Fps==60?2:1);
        SetChoices(quality,new[]{"720p","1080p","最高 4K"},settings.Height==720?0:settings.Height==2160?2:1);
        folder.Text=settings.Folder;folder.AccessibleName="录像保存目录";
        var fields=new[]{mode,display,fps,quality};
        for(int i=0;i<fields.Length;i++)fields[i].AccessibleName=labels[i].Text;
        browse.Click+=delegate {
            using(var chooser=new FolderBrowserDialog {Description="选择 MP4 录像的保存目录",SelectedPath=folder.Text}){
                if(chooser.ShowDialog(this)==DialogResult.OK)folder.Text=chooser.SelectedPath;
            }
        };
        close.DialogResult=DialogResult.Cancel;CancelButton=close;
        open.Click+=delegate {try{OpenFolder(ResolveFolder());}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}};
        save.Click+=delegate {Commit(DialogResult.OK);};start.Click+=delegate {Commit(DialogResult.Yes);};
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);
            var area=Screen.FromControl(this).WorkingArea;
            ClientSize=new Size(Math.Min(Studio.Px(595,s),area.Width-24),Math.Min(Studio.Px(613,s),area.Height-SystemInformation.CaptionHeight-30));
            MinimumSize=new Size(Math.Min(Studio.Px(462,s),area.Width-16),Math.Min(Studio.Px(370,s),area.Height-30));
        }
        ready=true;Reflow();
    }
    static CheckBox Option(string text)
    {
        return new CheckBox {Text=text,UseVisualStyleBackColor=false,BackColor=Color.White,ForeColor=Skin.Ink,Cursor=Cursors.Hand,Font=Studio.Body};
    }
    static void SetChoices(ComboBox box,string[] values,int index){box.Items.AddRange(values);box.SelectedIndex=index;}
    void Reflow()
    {
        if(!ready || WindowState==FormWindowState.Minimized)return;
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);Func<int,int> px=n=>Studio.Px(n,s);
            int pad=px(23),w=ClientSize.Width,h=ClientSize.Height;
            title.SetBounds(pad,px(12),w-2*pad,px(42));shortcut.SetBounds(pad,px(54),w-2*pad,px(25));
            footer.SetBounds(0,h-px(59),w,px(59));edge.SetBounds(0,0,w,1);
            start.SetBounds(w-pad-px(101),px(12),px(101),px(34));
            save.SetBounds(start.Left-px(99),px(12),px(91),px(34));
            close.SetBounds(save.Left-px(74),px(12),px(66),px(34));open.SetBounds(pad,px(12),px(102),px(34));
            int oldScroll=-viewport.AutoScrollPosition.Y;
            viewport.AutoScrollPosition=Point.Empty;viewport.SetBounds(pad,px(85),w-2*pad,Math.Max(1,footer.Top-px(94)));
            int total=px(455),width=viewport.Width-(total>viewport.Height?SystemInformation.VerticalScrollBarWidth+px(5):0);
            int inner=px(15),col=(width-3*inner)/2;
            sections[0].SetBounds(0,0,width,px(29));picture.SetBounds(0,px(29),width,px(134));
            var boxes=new[]{mode,display,fps,quality};
            for(int i=0;i<boxes.Length;i++){
                int x=inner+(i%2)*(col+inner),y=px(8+62*(i/2));
                labels[i].SetBounds(x,y,col,px(22));
                boxes[i].SetBounds(x,y+px(23),col,boxes[i].Height);
            }
            display.DropDownWidth=Math.Max(display.Width,px(245));
            sections[1].SetBounds(0,px(170),width,px(30));audio.SetBounds(0,px(200),width,px(138));
            var options=new[]{speakers,microphone,cursor,countdown};
            for(int i=0;i<options.Length;i++)
                options[i].SetBounds(inner+(i%2)*(col+inner),px(8+(i/2)*30),col,px(29));
            showInput.SetBounds(inner,px(68),width-2*inner,px(29));
            audioHint.SetBounds(inner,px(101),width-2*inner,px(27));
            sections[2].SetBounds(0,px(346),width,px(30));file.SetBounds(0,px(376),width,px(59));
            browse.SetBounds(width-inner-px(61),px(13),px(61),px(32));
            folder.SetBounds(inner,Math.Max(0,(file.Height-folder.PreferredHeight)/2),browse.Left-2*inner,folder.PreferredHeight);
            viewport.AutoScrollMinSize=new Size(0,total);
            viewport.AutoScrollPosition=new Point(0,oldScroll);
        }
    }
    protected override void OnResize(EventArgs e){base.OnResize(e);Reflow();}
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg==0x02e0 && ready)BeginInvoke((Action)Reflow);
    }
    string ResolveFolder(){
        string value=folder.Text.Trim();
        if(!Path.IsPathRooted(value))throw new InvalidOperationException("请选择有效的保存位置。");
        return Path.GetFullPath(value);
    }
    void Commit(DialogResult result){
        try{
            var settings=new RecordingOptions {Folder=ResolveFolder(),Region=mode.SelectedIndex==1,Display=screens[display.SelectedIndex].DeviceName,
                Microphone=microphone.Checked,Speakers=speakers.Checked,Cursor=cursor.Checked,Countdown=countdown.Checked,ShowInput=showInput.Checked,
                Fps=new[]{15,30,60}[fps.SelectedIndex],Height=new[]{720,1080,2160}[quality.SelectedIndex]};
            Directory.CreateDirectory(settings.Folder);
            settings.Save();Options=settings;DialogResult=result;
        }catch(Exception ex){MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    }
    internal static void OpenFolder(string path){
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
    }
}

internal sealed class RecordingControls : StudioWindow
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
    readonly Label status=new Label {AutoSize=true,ForeColor=Color.Firebrick,Anchor=AnchorStyles.Left};
    readonly Button pause=Skin.Button("暂停",false),stop=Skin.Button("取消",false);
    readonly FlowLayoutPanel strip=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,WrapContents=false};
    internal event Action TogglePause,Stop;
    bool closing;
    protected override bool ShowWithoutActivation {get{return true;}}
    internal RecordingControls(Rectangle area){
        Text="屏幕录像";AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;TopMost=true;ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.FixedToolWindow;
        BackColor=Skin.Paper;
        strip.Padding=new Padding(6);strip.Controls.AddRange(new Control[]{status,pause,stop});Controls.Add(strip);
        status.Text="准备录像 00:00:00";
        pause.Enabled=false;
        pause.Click+=delegate {if(TogglePause!=null)TogglePause();};
        stop.Click+=delegate {if(Stop!=null)Stop();};
        var screen=Screen.FromRectangle(area).WorkingArea;
        var size=strip.GetPreferredSize(Size.Empty);
        ClientSize=new Size(size.Width+8,size.Height+6);
        Location=new Point(screen.Left+12,screen.Bottom-Height-12);
        if(area.IntersectsWith(Bounds) && area.Top-screen.Top>=Height+18)Top=area.Top-Height-8;
    }
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);SetWindowDisplayAffinity(Handle,0x11);
    }
    internal void Prepare(int seconds){status.Text="开始录像 · "+seconds+" 秒";}
    internal void UpdateRecording(RecordingSession session){
        if(session.Stopping){status.Text="正在保存…";pause.Enabled=stop.Enabled=false;return;}
        pause.Enabled=stop.Enabled=true;
        pause.Text=session.Paused?"继续":"暂停";stop.Text="停止";
        var elapsed=session.Elapsed;
        status.Text=(session.Paused?"已暂停 ":"● 录制中 ")+((int)elapsed.TotalHours).ToString("00")+elapsed.ToString(@"\:mm\:ss");
    }
    internal void Finish(){closing=true;Close();}
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(!closing && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;if(Stop!=null)Stop();}
        base.OnFormClosing(e);
    }
}
