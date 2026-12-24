using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Shortcuts
{
    internal const int CaptureIndex=0, TranslationIndex=1, ClipboardIndex=2, PinIndex=3,
        RecordingIndex=4, OpenPanelIndex=5, SaveImageIndex=6, GlobalCount=7;
    internal static readonly string[] Names={"区域截图","截图翻译","剪贴板","悬浮截图","开始／停止录像","打开主面板","保存截图"};
    internal static readonly Keys[] Defaults={Keys.F4,Keys.F5,Keys.Control|Keys.Alt|Keys.V,Keys.Control|Keys.Alt|Keys.P,
        Keys.Control|Keys.Alt|Keys.R,Keys.Control|Keys.Alt|Keys.Space,Keys.None};
    internal static readonly int[] DisplayOrder={OpenPanelIndex,CaptureIndex,PinIndex,TranslationIndex,RecordingIndex,ClipboardIndex,SaveImageIndex};
    internal static bool Valid(Keys value)
    {
        if(value==Keys.None) return true;
        Keys k=value & Keys.KeyCode;
        if((value & ~(Keys.Control|Keys.Alt|Keys.Shift|Keys.KeyCode))!=0 || !Enum.IsDefined(typeof(Keys),k))return false;
        return k>=Keys.Back && k<=Keys.OemClear && k!=Keys.ControlKey && k!=Keys.ShiftKey && k!=Keys.Menu && k!=Keys.LWin && k!=Keys.RWin
            && !(k>=Keys.LShiftKey && k<=Keys.RMenu) && k!=Keys.Tab && k!=Keys.Escape;
    }
    internal static string Label(Keys value)
    {
        string prefix="";
        if((value & Keys.Control)!=0) prefix+="Ctrl + ";
        if((value & Keys.Alt)!=0) prefix+="Alt + ";
        if((value & Keys.Shift)!=0) prefix+="Shift + ";
        Keys k=value & Keys.KeyCode;
        return k==Keys.None ? prefix.TrimEnd(' ','+') : prefix+(k==Keys.Space?"空格":k>=Keys.D0 && k<=Keys.D9 ? ((int)k-(int)Keys.D0).ToString() : k.ToString());
    }
    internal static uint Native(Keys value)
    {
        return (uint)(0x4000 | ((value&Keys.Control)!=0?2:0) | ((value&Keys.Alt)!=0?1:0) | ((value&Keys.Shift)!=0?4:0));
    }
    internal static string PathName { get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PicLens","shortcuts.txt");} }
    internal static Keys[] Load(string path)
    {
        try {
            var lines=File.ReadAllLines(path);
            int previousGlobalCount;
            switch(lines.Length){
                case GlobalCount:
                case SaveImageIndex: previousGlobalCount=lines.Length;break;
                case 5:
                case 9: previousGlobalCount=5;break;
                case 10: previousGlobalCount=6;break;
                case 11: previousGlobalCount=7;break;
                default: return null;
            }
            bool legacy=lines.Length!=GlobalCount && lines.Length!=SaveImageIndex;
            var result=(Keys[])Defaults.Clone();
            var seen=new System.Collections.Generic.HashSet<Keys>();
            int i=0;
            for(;i<result.Length;i++){
                int index=legacy && i>=ClipboardIndex?i+1:i;
                if(index>=previousGlobalCount)break;
                int n;
                if(!int.TryParse(lines[index],out n)) return null;
                var key=(Keys)n;
                if(!Valid(key) || (key!=Keys.None && !seen.Add(key)))return null;
                result[i]=key;
            }
            for(;i<result.Length;i++)
                if(seen.Contains(result[i]))result[i]=Keys.None;
            return result;
        } catch(IOException){return null;} catch(UnauthorizedAccessException){return null;}
    }
    internal static string[] FindDuplicates(Keys[] values)
    {
        var errors=new string[values.Length];
        for(int i=0;i<values.Length;i++){
            if(values[i]==Keys.None)continue;
            int other=Array.IndexOf(values,values[i]);
            if(other==i)other=Array.IndexOf(values,values[i],i+1);
            if(other>=0)errors[i]=Names[i]+"与"+Names[other]+"都使用 "+Label(values[i])+"。";
        }
        return errors;
    }
    internal static void Save(string path,Keys[] values)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try {
            File.WriteAllLines(temp,Array.ConvertAll(values,k=>((int)k).ToString()));
            if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
        } finally {if(File.Exists(temp)) File.Delete(temp);}
    }
}


internal sealed class StartupRegistration
{
    internal const string TrayArgument="--tray";
    const string EntryName="PicLens";
    readonly string keyPath,command;

    internal StartupRegistration():this(@"Software\Microsoft\Windows\CurrentVersion\Run",Application.ExecutablePath){}
    internal StartupRegistration(string keyPath,string executable)
    {
        this.keyPath=keyPath;
        command="\""+executable+"\" "+TrayArgument;
    }

    internal bool IsEnabled()
    {
        using(var key=Registry.CurrentUser.OpenSubKey(keyPath))
            return key!=null && key.GetValue(EntryName)!=null;
    }

    internal void SetEnabled(bool enabled)
    {
        using(var key=enabled?Registry.CurrentUser.CreateSubKey(keyPath):Registry.CurrentUser.OpenSubKey(keyPath,true)){
            if(enabled)key.SetValue(EntryName,command,RegistryValueKind.String);
            else if(key!=null)key.DeleteValue(EntryName,false);
        }
    }
}

internal sealed class KeyRecorder : StudioButton
{
    internal Keys Chord {get;private set;}
    internal event Action ChordChanged;
    bool conflict,listening;
    internal KeyRecorder(Keys key):base("",ButtonLook.Quiet){SetChord(key);}
    internal void SetChord(Keys key)
    {
        bool changed=Chord!=key;
        Chord=key;listening=false;Text=key==Keys.None?"未设置":Shortcuts.Label(key);
        Invalidate();
        if(changed && ChordChanged!=null)ChordChanged();
    }
    internal void SetConflict(string error){conflict=error!=null;AccessibleDescription=error;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);listening=true;Invalidate();}
    protected override void OnClick(EventArgs e){base.OnClick(e);listening=true;Invalidate();}
    protected override void OnLostFocus(EventArgs e){listening=false;base.OnLostFocus(e);}
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        Keys k=keyData & Keys.KeyCode;
        if(k==Keys.Tab || k==Keys.Escape)return base.ProcessCmdKey(ref msg,keyData);
        if(Shortcuts.Valid(keyData))SetChord(keyData);
        return true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(Shortcuts.Valid(e.KeyData))SetChord(e.KeyData);
        e.SuppressKeyPress=true;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;float s=Studio.Scale(g);g.Clear(Color.White);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        bool active=listening || Focused;
        Color error=Color.FromArgb(166,57,49);
        var rect=new RectangleF(s/2,s/2,Width-s,Height-s);
        Studio.Tile(g,rect,6*s,conflict?Color.FromArgb(255,240,235):active || Hovered?Skin.Paper:Color.White,
            conflict?error:active?Skin.Accent:Color.Empty);
        var content=Rectangle.Inflate(ClientRectangle,-Studio.Px(8,s),0);
        if(listening || Chord==Keys.None || conflict)Studio.Text(g,listening?"请按新的快捷键…":Text,Studio.Body,content,
            conflict?error:listening?Skin.Accent:Skin.Muted,TextFormatFlags.Right);
        else Studio.KeysText(g,Text,content,false);
    }
}

internal sealed class ShortcutDialog : StudioWindow
{
    readonly Panel content=new Panel {AutoScroll=true},footer=new Panel {BackColor=Color.White},edge=new Panel {BackColor=Skin.Line};
    readonly Label heading=Studio.Label("快捷键设置",Studio.Title,Skin.Ink),
        help=Studio.Label("点选键位后按下新的组合键，保存后生效。",Studio.Body,Skin.Muted),
        message=Studio.Label("",Studio.Small,Skin.Muted);
    readonly Label[] labels=new Label[Shortcuts.Names.Length];
    readonly KeyRecorder[] fields=new KeyRecorder[Shortcuts.Names.Length];
    readonly Button[] clears=new Button[Shortcuts.Names.Length];
    readonly Panel[] separators=new Panel[Shortcuts.Names.Length];
    readonly Surface group=new Surface();
    readonly Surface destination=new Surface();
    readonly Surface launchOptions=new Surface();
    readonly Label destinationTitle=Studio.Label("截图保存位置",Studio.Strong,Skin.Ink),
        destinationPath=Studio.Label("",Studio.Small,Skin.Muted);
    readonly CheckBox saveNotice=new CheckBox {Text="快捷保存后显示提示",Font=Studio.Body,ForeColor=Skin.Ink};
    readonly CheckBox startAtLogin=new CheckBox {Text="开机自启（登录 Windows 后）",Font=Studio.Body,ForeColor=Skin.Ink};
    readonly StudioButton browseDestination=new StudioButton("更改",ButtonLook.Outline);
    readonly StudioButton video=new StudioButton("录像设置",ButtonLook.Outline){Symbol="\uE714"};
    readonly StudioButton reset=new StudioButton("恢复默认",ButtonLook.Quiet){Symbol="\uE777"},
        cancel=new StudioButton("取消",ButtonLook.Outline),save=new StudioButton("保存设置",ButtonLook.Primary);
    readonly Func<Keys[],string[]> check;
    bool ready,startupEnabled;
    public ShortcutDialog(Keys[] active,Func<Keys[],string[]> checkConflicts,Func<Keys[],string> apply,ScreenshotStorage screenshots,StartupRegistration startup)
    {
        check=checkConflicts;Text="设置 · PicLens";Font=Studio.Body;
        Icon=Icon.ExtractAssociatedIcon(typeof(ShortcutDialog).Assembly.Location);
        ForeColor=Skin.Ink;BackColor=Skin.Paper;AutoScaleMode=AutoScaleMode.None;
        MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        Controls.AddRange(new Control[]{heading,help,video,content,message,footer});
        footer.Controls.AddRange(new Control[]{edge,reset,cancel,save});
        content.Controls.AddRange(new Control[]{launchOptions,destination,group});
        launchOptions.Controls.Add(startAtLogin);
        string startupError=null;
        try{startAtLogin.Checked=startupEnabled=startup.IsEnabled();}
        catch(Exception ex){startAtLogin.Enabled=false;startupError=ex.Message;}
        startAtLogin.CheckedChanged+=delegate {
            if(startAtLogin.Checked==startupEnabled)return;
            try{
                startup.SetEnabled(startAtLogin.Checked);
                startupEnabled=startAtLogin.Checked;
                message.ForeColor=Skin.Accent;
                message.Text=startupEnabled?"开机自启已开启。":"开机自启已关闭。";
            }catch(Exception ex){
                startAtLogin.Checked=startupEnabled;
                message.ForeColor=Color.Firebrick;
                message.Text="无法更改开机自启："+ex.Message;
            }
        };
        destination.Controls.AddRange(new Control[]{destinationTitle,destinationPath,browseDestination,saveNotice});
        destinationPath.Text=screenshots.Folder;
        saveNotice.Checked=screenshots.ShowSaveNotice;
        saveNotice.CheckedChanged+=delegate {
            if(saveNotice.Checked==screenshots.ShowSaveNotice)return;
            try{
                screenshots.ChangeSaveNotice(saveNotice.Checked);
                message.ForeColor=Skin.Accent;
                message.Text="截图保存提示设置已更新";
            }catch(Exception ex){
                saveNotice.Checked=screenshots.ShowSaveNotice;
                message.ForeColor=Color.Firebrick;
                message.Text=ex.Message;
            }
        };
        browseDestination.AccessibleName="更改截图保存位置";
        browseDestination.Click+=delegate {
            using(var chooser=new FolderBrowserDialog {Description="选择保存截图的文件夹",SelectedPath=screenshots.Folder}){
                if(chooser.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    screenshots.ChangeFolder(chooser.SelectedPath);
                    destinationPath.Text=screenshots.Folder;
                    message.ForeColor=Skin.Accent;
                    message.Text="截图保存位置已更新";
                }catch(Exception ex){
                    message.ForeColor=Color.Firebrick;
                    message.Text=ex.Message;
                }
            }
        };
        for(int row=0;row<Shortcuts.DisplayOrder.Length;row++){
            int i=Shortcuts.DisplayOrder[row];
            labels[i]=Studio.Label(Shortcuts.Names[i],Studio.Body,Skin.Ink);
            var field=fields[i]=new KeyRecorder(active[i]){AccessibleName=Shortcuts.Names[i]+"快捷键",TabIndex=row*2};
            field.ChordChanged+=delegate {if(ready)ValidateShortcuts();};
            var clear=clears[i]=new StudioButton("",ButtonLook.Quiet){Symbol="\uE711",AccessibleName="清除"+Shortcuts.Names[i]+"快捷键",TabIndex=row*2+1};
            clear.Click+=delegate {field.SetChord(Keys.None);};
            group.Controls.AddRange(new Control[]{labels[i],field,clear});
            if(row!=fields.Length-1){
                separators[i]=new Panel {BackColor=Skin.Line};group.Controls.Add(separators[i]);
            }
        }
        video.Click+=delegate {DialogResult=DialogResult.Retry;};
        reset.Click+=delegate {
            ready=false;
            try{for(int i=0;i<fields.Length;i++)fields[i].SetChord(Shortcuts.Defaults[i]);}
            finally{ready=true;}
            ValidateShortcuts();
        };
        cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        save.Click+=delegate {
            if(!ValidateShortcuts())return;
            string error=apply(Array.ConvertAll(fields,field=>field.Chord));
            if(string.IsNullOrEmpty(error))DialogResult=DialogResult.OK;
            else {message.ForeColor=Color.Firebrick;message.Text=error;}
        };
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);
            var area=Screen.FromControl(this).WorkingArea;
            ClientSize=new Size(Math.Min(Studio.Px(550,s),area.Width-24),Math.Min(Studio.Px(675,s),area.Height-SystemInformation.CaptionHeight-30));
            MinimumSize=new Size(Math.Min(Studio.Px(430,s),area.Width-16),Math.Min(Studio.Px(365,s),area.Height-30));
        }
        ready=true;Reflow();ActiveControl=save;ValidateShortcuts();
        if(startupError!=null){message.ForeColor=Color.Firebrick;message.Text="无法读取开机自启设置："+startupError;}
    }
    bool ValidateShortcuts()
    {
        var errors=check(Array.ConvertAll(fields,field=>field.Chord));
        int first=Array.FindIndex(errors,error=>error!=null);
        for(int i=0;i<fields.Length;i++)fields[i].SetConflict(errors[i]);
        message.ForeColor=first<0?Skin.Accent:Color.Firebrick;
        message.Text=first<0?"快捷键无冲突":errors[first];
        return first<0;
    }
    void Reflow()
    {
        if(!ready || WindowState==FormWindowState.Minimized)return;
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);Func<int,int> px=n=>Studio.Px(n,s);
            int w=ClientSize.Width,h=ClientSize.Height,pad=px(23),footerH=px(59),noteH=px(32);
            heading.SetBounds(pad,px(13),w-2*pad-px(110),px(42));
            video.SetBounds(w-pad-px(105),px(20),px(105),px(32));
            help.SetBounds(pad,px(55),w-2*pad,px(25));
            footer.SetBounds(0,h-footerH,w,footerH);
            edge.SetBounds(0,0,w,1);
            reset.SetBounds(pad,px(12),px(105),px(34));
            save.SetBounds(w-pad-px(99),px(12),px(99),px(34));
            cancel.SetBounds(save.Left-px(78),px(12),px(70),px(34));
            message.SetBounds(pad,footer.Top-noteH,w-2*pad,noteH);
            int oldScroll=-content.AutoScrollPosition.Y;
            content.AutoScrollPosition=Point.Empty;
            content.SetBounds(pad,px(90),w-2*pad,Math.Max(1,message.Top-px(90)));
            int row=px(42),inset=px(5);
            int launchHeight=px(42),folderTop=launchHeight+px(10);
            int folderHeight=px(93),groupTop=folderTop+folderHeight+px(10);
            int groupHeight=fields.Length*row+2*inset,total=groupTop+groupHeight;
            int width=content.Width-(total>content.Height?SystemInformation.VerticalScrollBarWidth+px(5):0);
            launchOptions.SetBounds(0,0,width,launchHeight);
            startAtLogin.SetBounds(px(16),px(5),width-px(32),px(32));
            destination.SetBounds(0,folderTop,width,folderHeight);
            browseDestination.SetBounds(width-px(72),px(15),px(56),px(32));
            destinationTitle.SetBounds(px(16),px(5),browseDestination.Left-px(24),px(27));
            destinationPath.SetBounds(px(16),px(30),browseDestination.Left-px(24),px(24));
            saveNotice.SetBounds(px(16),px(59),width-px(32),px(25));
            group.SetBounds(0,groupTop,width,groupHeight);
            for(int index=0;index<Shortcuts.DisplayOrder.Length;index++){
                int i=Shortcuts.DisplayOrder[index],top=inset+index*row;
                int clearX=width-px(41),keyWidth=Math.Min(px(243),width/2);
                int keyX=clearX-px(5)-keyWidth;
                labels[i].SetBounds(px(16),top,keyX-px(18),row);
                fields[i].SetBounds(keyX,top+px(4),keyWidth,row-px(8));
                clears[i].SetBounds(clearX,top+(row-px(27))/2,px(27),px(27));
                if(separators[i]!=null)separators[i].SetBounds(px(16),top+row-1,width-px(32),1);
            }
            content.AutoScrollMinSize=new Size(0,total);
            content.AutoScrollPosition=new Point(0,oldScroll);
        }
    }
    protected override void OnResize(EventArgs e){base.OnResize(e);Reflow();}
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg==0x02e0 && ready)BeginInvoke((Action)Reflow);
    }
}
