using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [STAThread] static void Main(string[] args)
    {
        bool startInTray=Array.IndexOf(args,StartupRegistration.TrayArgument)>=0;
        try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
        bool owner;
        using (var instance = new Mutex(true, @"Local\PicLens.Capture.Desktop", out owner))
        {
            if (!owner) {
                if(!startInTray)MessageBox.Show("截图台已在通知区域运行。刚替换程序的话，请先从托盘菜单退出旧版，再打开新版。", "截图台");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Desk {StartInTray=startInTray});
        }
    }
}

internal sealed class RegionPicker : Form
{
    readonly Bitmap frame;
    readonly Surface tools=new Surface();
    readonly Label instruction=Studio.Label("拖动选择区域",Studio.Strong,Skin.Ink);
    readonly StudioButton cancel=new StudioButton("取消",ButtonLook.Quiet){Symbol="\uE711"};
    Rectangle toolbarScreen;
    Point start, last;
    bool dragging;
    public Rectangle Selection { get; private set; }
    public RegionPicker(Bitmap image, Rectangle bounds)
    {
        frame = image;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;
        tools.Cursor=Cursors.Default;
        tools.Controls.AddRange(new Control[]{instruction,cancel});
        Controls.Add(tools);
        cancel.Click+=delegate {DialogResult=DialogResult.Cancel;};
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
    }
    protected override void OnShown(EventArgs e){base.OnShown(e);PlaceTools();}
    void PlaceTools()
    {
        var screen=Screen.FromPoint(Cursor.Position).Bounds;
        if(screen==toolbarScreen)return;
        toolbarScreen=screen;
        var origin=PointToClient(screen.Location);
        using(var g=CreateGraphics()){
            float scale=Studio.Scale(g);
            int width=Studio.Px(204,scale);
            tools.SetBounds(origin.X+(screen.Width-width)/2,origin.Y+Studio.Px(16,scale),width,Studio.Px(42,scale));
            instruction.Bounds=Studio.Box(14,0,111,42,scale);
            cancel.Bounds=Studio.Box(128,5,69,32,scale);
        }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
        if (e.Button == MouseButtons.Left) {
            start=last=e.Location;
            tools.Hide();
            dragging=Capture=true;
            Invalidate();
        }
    }
    Rectangle Selected(Point p)
    {
        return Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(Math.Min(start.X,p.X),Math.Min(start.Y,p.Y),Math.Max(start.X,p.X),Math.Max(start.Y,p.Y)));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(dragging){last=e.Location;Invalidate();}
        else PlaceTools();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) return;
        Selection = Selected(e.Location);
        dragging = Capture = false;
        if (Selection.Width > 1 && Selection.Height > 1) DialogResult = DialogResult.OK;
        else { PlaceTools();tools.Show(); }
        Invalidate();
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if(!Capture && dragging){dragging=false;PlaceTools();tools.Show();Invalidate();}
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImageUnscaled(frame, 0, 0);
        using (var shade = new SolidBrush(Color.FromArgb(155, 16, 16, 20))) g.FillRectangle(shade, ClientRectangle);
        var r = Selected(last);
        if (dragging && r.Width > 0 && r.Height > 0)
        {
            var state=g.Save();
            g.SetClip(r,CombineMode.Intersect);
            g.DrawImageUnscaled(frame,0,0);
            g.Restore(state);
            var border=new Rectangle(r.X,r.Y,Math.Max(1,r.Width-1),Math.Max(1,r.Height-1));
            using(var edge=new Pen(Color.FromArgb(150,29,30,39),2))g.DrawRectangle(edge,border);
            using(var light=new Pen(Color.White,Math.Max(2,Studio.Scale(g)*1.4f)){DashPattern=new[]{3f,2.6f}})
                g.DrawRectangle(light,border);
        }
    }
}

internal sealed class Desk : StudioWindow
{
    [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    static readonly int[] actionIds={Shortcuts.CaptureIndex,Shortcuts.TranslationIndex,Shortcuts.ClipboardIndex,
        Shortcuts.PinIndex,Shortcuts.RecordingIndex};
    readonly Button[] actions = new Button[actionIds.Length];
    readonly ToolStripMenuItem[] trayActions = new ToolStripMenuItem[Shortcuts.GlobalCount];
    readonly bool[] registered = new bool[Shortcuts.GlobalCount];
    Keys[] bindings;
    readonly ClipboardHistory history=new ClipboardHistory();
    HistoryWindow historyWindow;
    readonly StudioButton settings=new StudioButton("设置",ButtonLook.Quiet){Symbol="\uE713"};
    readonly StudioButton help=new StudioButton("使用帮助",ButtonLook.Quiet){Symbol="\uE946"};
    readonly StudioButton home=new StudioButton("工作台",ButtonLook.Selected){Symbol="\uE80F"};
    readonly Panel header=new Panel {BackColor=Color.White}, headerLine=new Panel {BackColor=Skin.Line};
    readonly Brand brand=new Brand();
    readonly Label heading=Studio.Label("截图工作台",Studio.Title,Skin.Ink);
    readonly Label workspaceTitle=Studio.Label("文字翻译",Studio.CardTitle,Skin.Ink);
    readonly Surface utilities=new Surface(),paper=new Surface();
    readonly Panel rule=new Panel {BackColor=Skin.Line};
    readonly Label status=Studio.Label("就绪   ·   关闭窗口后可从系统托盘打开",Studio.Small,Skin.Muted);
    readonly PlainEditor source=new PlainEditor(),translated=new PlainEditor();
    readonly ComboBox target=new LanguageBox(),from=new LanguageBox();
    readonly StudioButton translate=new StudioButton("翻译原文",ButtonLook.Primary){Symbol="\uE72A"};
    readonly StudioButton save=new StudioButton("另存为",ButtonLook.Outline){Symbol="\uE74E"};
    readonly StudioButton copySource=new StudioButton("复制",ButtonLook.Quiet){Symbol="\uE8C8"},
        copyTranslation=new StudioButton("复制",ButtonLook.Quiet){Symbol="\uE8C8"};
    readonly EditorPane originalPane,resultPane;
    readonly Panel[] utilityRules={new Panel {BackColor=Skin.Line},new Panel {BackColor=Skin.Line}};
    bool dashboardReady;
    bool configuring, listening;
    IntPtr hotkeyWindow;
    readonly ToolTip keyHints=new ToolTip();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly PopupMenu trayMenu=new PopupMenu();
    readonly System.Windows.Forms.Timer revealTimer=new System.Windows.Forms.Timer {Interval=15};
    Rectangle revealTargetBounds;
    int revealStartY,revealFrame;
    Bitmap recent;
    CaptureTranslationWindow latestTranslation;
    HelpDialog helpDialog;
    bool busy, exiting;
    readonly string shortcutsPath;
    readonly ScreenshotStorage screenshots;
    readonly StartupRegistration startup=new StartupRegistration();
    RecordingSession recording;
    bool preparingRecording, cancelRecording, recordingOptionsOpen;
    internal bool StartInTray {get;set;}
    public Desk() : this(Shortcuts.PathName) {}
    internal Desk(string settingsPath)
    {
        SuspendLayout();
        shortcutsPath=settingsPath;
        screenshots=new ScreenshotStorage(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)),"screenshot-folder.txt"));
        Text = "截图台 · PicLens";
        Icon=Icon.ExtractAssociatedIcon(typeof(Desk).Assembly.Location);
        Font=Studio.Body;
        BackColor=Skin.Paper;ForeColor=Skin.Ink;
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterScreen;
        DoubleBuffered=true;
        header.Controls.AddRange(new Control[]{brand,home,settings,help,headerLine});
        Controls.AddRange(new Control[]{header,heading,save,utilities,workspaceTitle,translate,paper,status});
        home.Click+=delegate {source.Focus();};
        settings.Click+=delegate {Configure();};
        help.Click+=delegate {ShowHelp();};
        for(int i=0;i<actionIds.Length;i++){
            int id=actionIds[i];
            var card=new ActionCard(id){Text=ActionName(id)};
            actions[i]=card;
            card.Click+=delegate {RunAction(id);};
            if(id<Shortcuts.ClipboardIndex)Controls.Add(card);else utilities.Controls.Add(card);
        }
        utilities.Controls.AddRange(utilityRules);
        from.Items.Add("自动检测");from.Items.AddRange(TextTranslation.Languages);
        target.Items.AddRange(TextTranslation.Languages);
        from.SelectedIndex=target.SelectedIndex=0;
        originalPane=new EditorPane(false,source,from,copySource);
        resultPane=new EditorPane(true,translated,target,copyTranslation);
        paper.Controls.AddRange(new Control[]{originalPane,resultPane,rule});
        translate.Click+=async delegate {
            if(busy)return;
            SetBusy(true);
            try {await Translate();} catch(Exception ex){Report(ex);} finally {SetBusy(false);}
        };
        copySource.Click+=delegate {Copy(source.Text);};
        copyTranslation.Click+=delegate {Copy(translated.Text);};
        save.Click+=delegate {SaveImageAs();};save.Enabled=false;
        source.TextChanged+=delegate {translate.Enabled=!busy && source.Text.Trim().Length>0;};
        translate.Enabled=false;
        foreach(int id in Shortcuts.DisplayOrder){
            if(id==Shortcuts.SaveImageIndex)continue;
            if(id==Shortcuts.OpenPanelIndex){
                trayActions[id]=trayMenu.AddAction(ActionName(id),"\uE80F",delegate {Reveal();});
                trayMenu.Items.Add(new ToolStripSeparator());
            }else{
                trayActions[id]=trayMenu.AddAction(ActionName(id),ActionCard.Symbols[id],delegate {RunAction(id);});
            }
        }
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.AddAction("快捷键设置","\uE713",delegate {Reveal();Configure();});
        trayMenu.AddAction("使用帮助","\uE946",delegate {ShowHelp();});
        trayMenu.AddAction("打开截图目录","\uE8B7",delegate {
            try{RecordingDialog.OpenFolder(screenshots.Folder);}
            catch(Exception ex){Report(ex);}
        });
        trayMenu.AddAction("打开录像目录","\uE8B7",delegate {
            try{RecordingDialog.OpenFolder(RecordingOptions.Load().Folder);}
            catch(Exception ex){Report(ex);}
        });
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.AddAction("退出","\uE8BB",delegate {exiting=true;Close();});
        tray.Icon=Icon;
        tray.Text="截图台 · PicLens";
        tray.ContextMenuStrip=trayMenu;
        tray.MouseClick+=delegate(object sender, MouseEventArgs e) {
            if(e.Button==MouseButtons.Left && IsHandleCreated) BeginInvoke((Action)Reveal);
        };
        revealTimer.Tick+=delegate { AnimateReveal(); };
        tray.Visible=true;
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);
            Rectangle area=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=new Size(Math.Min(Studio.Px(680,s),area.Width),Math.Min(Studio.Px(476,s),area.Height));
            ClientSize=new Size(Math.Min(Studio.Px(960,s),area.Width-18),Math.Min(Studio.Px(634,s),area.Height-SystemInformation.CaptionHeight-24));
        }
        dashboardReady=true;
        ResumeLayout(true);
        SizeDashboard();
        ActiveControl=home;
    }
    void SizeDashboard()
    {
        if(!dashboardReady || WindowState==FormWindowState.Minimized || IsDisposed)return;
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);
            Func<int,int> px=n=>Studio.Px(n,s);
            int w=ClientSize.Width,h=ClientSize.Height;
            bool shortWindow=h<px(545);
            int pad=w<px(790)?px(18):px(28),body=w-pad*2,gap=px(10);
            int headerHeight=px(shortWindow?47:55);
            header.SetBounds(0,0,w,headerHeight);
            headerLine.SetBounds(0,headerHeight-1,w,1);
            brand.SetBounds(pad,0,px(145),headerHeight);
            int navY=(headerHeight-px(32))/2;
            help.SetBounds(w-pad-px(96),navY,px(96),px(32));
            settings.SetBounds(help.Left-px(74),navY,px(70),px(32));
            home.SetBounds(settings.Left-px(87),navY,px(81),px(32));
            int y=headerHeight+px(shortWindow?7:16);
            heading.SetBounds(pad,y,body-px(130),px(41));
            save.SetBounds(w-pad-px(104),y+px(5),px(104),px(32));
            y+=px(shortWindow?45:53);
            int cardHeight=px(shortWindow?98:122);
            int primary=(int)((body-gap)*.53f);
            actions[0].SetBounds(pad,y,primary,cardHeight);
            actions[1].SetBounds(pad+primary+gap,y,body-primary-gap,cardHeight);
            y+=cardHeight+px(8);
            int strip=px(shortWindow?36:44);
            utilities.SetBounds(pad,y,body,strip);
            int unit=(body-2*px(5))/3;
            for(int i=0;i<3;i++){
                int left=px(5)+i*unit;
                actions[i+2].SetBounds(left+px(2),px(3),unit-px(4),strip-px(6));
                if(i<2)utilityRules[i].SetBounds(left+unit,px(10),1,strip-px(20));
            }
            y+=strip+px(shortWindow?8:17);
            workspaceTitle.SetBounds(pad,y,body/2,px(34));
            translate.SetBounds(w-pad-px(111),y,px(111),px(34));
            y+=px(shortWindow?39:44);
            int bottom=px(shortWindow?24:33);
            paper.SetBounds(pad,y,body,Math.Max(px(76),h-bottom-y));
            int half=body/2,inset=px(4);
            originalPane.SetBounds(inset,inset,half-inset-1,paper.Height-2*inset);
            rule.SetBounds(half,px(12),1,paper.Height-2*px(12));
            resultPane.SetBounds(half+1,inset,body-half-inset-1,paper.Height-2*inset);
            status.SetBounds(pad,h-bottom,body,bottom);
        }
    }
    protected override void OnResize(EventArgs e){base.OnResize(e);SizeDashboard();}
    protected override void OnLoad(EventArgs e){base.OnLoad(e);SizeDashboard();}
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        hotkeyWindow=Handle;
        var saved=Shortcuts.Load(shortcutsPath);
        bindings=saved??(Keys[])Shortcuts.Defaults.Clone();
        for(int i=0;i<Shortcuts.GlobalCount;i++){
            Keys fallback=Keys.F7+i;
            if(!Bind(i,bindings[i]) && saved==null){
                foreach(var mods in new[]{Keys.Control|Keys.Alt,Keys.Control|Keys.Shift,Keys.Control|Keys.Shift|Keys.Alt,Keys.Alt|Keys.Shift}){
                    if(Bind(i,mods|fallback)) break;
                }
            }
        }
        UpdateButtons(); listening=ClipboardHistory.AddClipboardFormatListener(hotkeyWindow);
    }
    bool Bind(int i,Keys key)
    {
        if(key==Keys.None){registered[i]=false;bindings[i]=key;return true;}
        registered[i]=RegisterHotKey(hotkeyWindow,100+i,Shortcuts.Native(key),(uint)(key&Keys.KeyCode));
        if(registered[i]) bindings[i]=key;
        return registered[i];
    }
    static string ActionName(int id){return id==Shortcuts.RecordingIndex?"录像":Shortcuts.Names[id];}
    string ShortcutStatus(int id)
    {
        return bindings[id]==Keys.None?"未设置":registered[id]?Shortcuts.Label(bindings[id]):"快捷键不可用";
    }
    void ShowHelp()
    {
        if(helpDialog!=null){helpDialog.Activate();return;}
        using(var dialog=new HelpDialog(ShortcutStatus)){
            helpDialog=dialog;
            try{
                if(Visible && WindowState!=FormWindowState.Minimized)dialog.ShowDialog(this);
                else{
                    dialog.StartPosition=FormStartPosition.CenterScreen;
                    dialog.ShowDialog();
                }
            }finally{helpDialog=null;}
        }
    }
    void UpdateButtons()
    {
        for(int i=0;i<actionIds.Length;i++){
            int id=actionIds[i];
            actions[i].Text=ActionName(id)+"\n"+ShortcutStatus(id);
            keyHints.SetToolTip(actions[i],actions[i].Text.Replace("\n","   ·   "));
            actions[i].Invalidate();
        }
        for(int id=0;id<trayActions.Length;id++)
            if(trayActions[id]!=null)trayActions[id].ShortcutKeyDisplayString=registered[id]?Shortcuts.Label(bindings[id]):"";
        keyHints.SetToolTip(save,registered[Shortcuts.SaveImageIndex]?"另存为 · 快捷保存 "+Shortcuts.Label(bindings[Shortcuts.SaveImageIndex]):"另存为");
    }
    void ReleaseKeys()
    {
        for(int i=0;i<Shortcuts.GlobalCount;i++) if(registered[i]){
            UnregisterHotKey(hotkeyWindow,100+i); registered[i]=false;
        }
    }
    string[] CheckKeys(Keys[] proposed)
    {
        var errors=Shortcuts.FindDuplicates(proposed);
        const int probeId=0x4060;
        for(int i=0;i<Shortcuts.GlobalCount;i++){
            Keys key=proposed[i];
            if(key==Keys.None || errors[i]!=null)continue;
            if(RegisterHotKey(IntPtr.Zero,probeId,Shortcuts.Native(key),(uint)(key&Keys.KeyCode)))
                UnregisterHotKey(IntPtr.Zero,probeId);
            else
                errors[i]=Shortcuts.Names[i]+"的 "+Shortcuts.Label(key)+" 已被系统或其他应用占用。";
        }
        return errors;
    }
    string ApplyKeys(Keys[] proposed)
    {
        string conflict=Array.Find(Shortcuts.FindDuplicates(proposed),error=>error!=null);
        if(conflict!=null)return conflict;
        var original=(Keys[])bindings.Clone();
        ReleaseKeys();
        try{
            for(int i=0;i<Shortcuts.GlobalCount;i++)
                if(!Bind(i,proposed[i])) throw new InvalidOperationException(Shortcuts.Names[i]+"的 "+Shortcuts.Label(proposed[i])+" 已被占用，请更换。");
            Shortcuts.Save(shortcutsPath,proposed); bindings=(Keys[])proposed.Clone();UpdateButtons();status.Text="快捷键已保存并生效"; return "";
        }catch(Exception ex){
            ReleaseKeys(); bindings=original;
            UpdateButtons(); return ex.Message;
        }
    }
    void Configure()
    {
        if(configuring || busy || preparingRecording || recording!=null) return; configuring=true;
        DialogResult result;
        ReleaseKeys();
        try {using(var dialog=new ShortcutDialog(bindings,CheckKeys,ApplyKeys,screenshots,startup)) result=dialog.ShowDialog(this);}
        finally {
            for(int i=0;i<Shortcuts.GlobalCount;i++) if(!registered[i]) Bind(i,bindings[i]);
            UpdateButtons();configuring=false;
        }
        if(result==DialogResult.Retry)ShowRecordingOptions();
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        if(listening) ClipboardHistory.RemoveClipboardFormatListener(hotkeyWindow);
        listening=false;
        ReleaseKeys();
        hotkeyWindow=IntPtr.Zero;
        base.OnHandleDestroyed(e);
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x02e0 && IsHandleCreated) BeginInvoke((Action)SizeDashboard);
        if(m.Msg==0x031d && listening && !exiting) history.Notify();
        if(m.Msg==0x0312 && !configuring) {
            int id=m.WParam.ToInt32()-100;
            if(id==Shortcuts.RecordingIndex)BeginInvoke((Action)ToggleRecording);
            else if(id==Shortcuts.OpenPanelIndex)BeginInvoke((Action)Reveal);
            else if(id==Shortcuts.SaveImageIndex)BeginInvoke((Action)SaveImage);
            else if(id>=0 && id<Shortcuts.RecordingIndex)BeginInvoke((Action)(()=>RunAction(id)));
        }
        base.WndProc(ref m);
    }
    void Reveal()
    {
        if(IsDisposed || exiting)return;
        bool animate=!Visible || WindowState==FormWindowState.Minimized;
        if(!Visible)Opacity=0;
        Show();
        WindowState=FormWindowState.Normal;
        Activate();
        if(animate)BeginReveal();
    }
    void BeginReveal()
    {
        revealTimer.Stop();
        revealFrame=0;
        revealTargetBounds=Bounds;
        int offset=Math.Max(4,(int)Math.Round(DeviceDpi*7/96f));
        revealStartY=revealTargetBounds.Y+offset;
        SetBounds(revealTargetBounds.X,revealStartY,revealTargetBounds.Width,revealTargetBounds.Height);
        Opacity=0;
        revealTimer.Start();
    }
    void AnimateReveal()
    {
        const int frames=12;
        revealFrame++;
        double progress=Math.Min(1.0,revealFrame/(double)frames);
        double eased=1-Math.Pow(1-progress,3);
        int y=revealTargetBounds.Y+(int)Math.Round((1-eased)*(revealStartY-revealTargetBounds.Y));
        SetBounds(revealTargetBounds.X,y,revealTargetBounds.Width,revealTargetBounds.Height);
        Opacity=eased;
        if(progress>=1){
            revealTimer.Stop();
            Bounds=revealTargetBounds;
            Opacity=1;
        }
    }
    protected override void SetVisibleCore(bool value)
    {
        if(value && StartInTray){
            StartInTray=false;
            if(!IsHandleCreated)CreateHandle();
            return;
        }
        base.SetVisibleCore(value);
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if(e.CloseReason==CloseReason.UserClosing && !exiting) { e.Cancel=true; Hide(); return; }
        if(exiting && (recording!=null || preparingRecording)){
            e.Cancel=true;StopRecording();return;
        }
        if(helpDialog!=null)helpDialog.Close();
        if(historyWindow!=null && !historyWindow.IsDisposed) historyWindow.Close();
        history.Dispose(); keyHints.Dispose(); revealTimer.Stop(); revealTimer.Dispose(); tray.Dispose(); trayMenu.Dispose(); if(recent!=null) recent.Dispose(); base.OnFormClosing(e);
    }
    void SetBusy(bool value)
    {
        busy=value; settings.Enabled=!busy; foreach(var b in actions) b.Enabled=!busy;
        translate.Enabled=!busy && source.Text.Trim().Length>0; from.Enabled=target.Enabled=!busy; source.ReadOnly=busy;
    }
    void RunAction(int mode)
    {
        if(mode==Shortcuts.RecordingIndex){
            if(recording!=null || preparingRecording)StopRecording();
            else ShowRecordingOptions();
            return;
        }
        if(busy || configuring || preparingRecording || recordingOptionsOpen) return;
        if(mode==Shortcuts.ClipboardIndex){
            if(historyWindow==null || historyWindow.IsDisposed) historyWindow=new HistoryWindow(history);
            historyWindow.Show(); historyWindow.WindowState=FormWindowState.Normal; historyWindow.Activate();
            if(!listening) MessageBox.Show(historyWindow,"Windows 剪贴板监听未启动，请重新打开截图台。");
        }else BeginCapture(mode);
    }
    void ShowRecordingOptions()
    {
        if(busy || configuring || preparingRecording || recording!=null || recordingOptionsOpen)return;
        RecordingOptions next=null;
        recordingOptionsOpen=true;
        try{
            string key=registered[Shortcuts.RecordingIndex]?"开始／停止快捷键  "+Shortcuts.Label(bindings[Shortcuts.RecordingIndex]):"可在快捷键设置中设置开始／停止录像";
            using(var dialog=new RecordingDialog(RecordingOptions.Load(),key)){
                var result=Visible?dialog.ShowDialog(this):dialog.ShowDialog();
                if(result==DialogResult.Yes)next=dialog.Options;
                if(result==DialogResult.OK)status.Text="录像设置已保存";
            }
        }finally{recordingOptionsOpen=false;}
        if(next!=null)BeginRecording(next);
    }
    void ToggleRecording()
    {
        if(recording!=null || preparingRecording){StopRecording();return;}
        if(!busy && !configuring && !recordingOptionsOpen)BeginRecording(RecordingOptions.Load());
    }
    void StopRecording()
    {
        cancelRecording=true;
        if(recording!=null)recording.Stop();
    }
    async void BeginRecording(RecordingOptions options)
    {
        preparingRecording=true;cancelRecording=false;
        bool restore=Visible && WindowState!=FormWindowState.Minimized;
        RecordingControls controls=null;
        RecordedInput input=null;
        var timer=new System.Windows.Forms.Timer {Interval=150};
        try{
            var screen=Array.Find(Screen.AllScreens,s=>s.DeviceName==options.Display)??Screen.PrimaryScreen;
            Rectangle area=screen.Bounds;
            Hide();
            await Task.Delay(200);
            if(cancelRecording)return;
            if(options.Region){
                var bounds=SystemInformation.VirtualScreen;
                using(var image=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb)){
                    using(var g=Graphics.FromImage(image))DesktopFrames.CopyDesktop(g,bounds);
                    using(var picker=new RegionPicker(image,bounds)){
                        if(picker.ShowDialog()!=DialogResult.OK || cancelRecording)return;
                        area=picker.Selection;area.Offset(bounds.Location);
                    }
                }
                if(area.Width<16 || area.Height<16)throw new InvalidOperationException("请框选至少 16 × 16 像素的区域。");
            }
            controls=new RecordingControls(area);
            controls.Stop+=StopRecording;
            controls.TogglePause+=delegate {if(recording!=null)recording.TogglePause();};
            controls.Show();
            for(int remaining=options.Countdown?3:0;remaining>0;remaining--){
                controls.Prepare(remaining);
                for(int part=0;part<10 && !cancelRecording;part++)await Task.Delay(100);
                if(cancelRecording)return;
            }
            if(options.ShowInput)input=new RecordedInput();
            recording=new RecordingSession(area,options,input);
            preparingRecording=false;
            tray.Text="截图台 · 正在录像";
            timer.Tick+=delegate {controls.UpdateRecording(recording);};
            controls.UpdateRecording(recording);timer.Start();
            string output=await recording.Start();
            if(output!=null){
                status.Text="录像已保存 · "+Path.GetFileName(output);
                tray.ShowBalloonTip(4500,"录像已保存",output,ToolTipIcon.Info);
            }
        }catch(Exception ex){
            status.Text="录像失败";
            MessageBox.Show(ex.Message,"录像 · PicLens",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }finally{
            timer.Stop();timer.Dispose();
            if(input!=null)input.Dispose();
            if(controls!=null && !controls.IsDisposed)controls.Finish();
            recording=null;preparingRecording=false;
            if(exiting)Close();
            else{
                tray.Text="截图台 · PicLens";
                if(restore)Reveal();
            }
        }
    }
    async void BeginCapture(int mode)
    {
        if(busy) return;
        SetBusy(true);
        bool restore=Visible && WindowState!=FormWindowState.Minimized;
        try
        {
            Hide(); await Task.Delay(200);
            var bounds=SystemInformation.VirtualScreen;
            Point pinLocation;
            using(var image=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb))
            {
                using(var g=Graphics.FromImage(image))DesktopFrames.CopyDesktop(g,bounds);
                using(var picker=new RegionPicker(image,bounds))
                {
                    if(picker.ShowDialog()!=DialogResult.OK) { if(restore) Reveal(); return; }
                    var next=image.Clone(picker.Selection,PixelFormat.Format32bppRgb);
                    pinLocation=new Point(bounds.Left+picker.Selection.Left,bounds.Top+picker.Selection.Top);
                    if(recent!=null) recent.Dispose(); recent=next; save.Enabled=true;
                }
            }
            if(mode==Shortcuts.PinIndex){
                if(restore) Reveal();
                ShowPinnedCapture(pinLocation);
                status.Text="悬浮截图   ·   拖动移动，右键编辑或关闭"; return;
            }
            if(mode==Shortcuts.CaptureIndex)
            {
                if(restore) Reveal();
                Clipboard.SetImage(recent);
                status.Text="截图已复制   ·   "+recent.Width+" × "+recent.Height+" px";
                return;
            }
            ShowCaptureTranslation(new Rectangle(pinLocation,recent.Size),restore);
        }
        catch(Exception ex) { Reveal(); Report(ex); }
        finally { SetBusy(false); }
    }
    void ShowPinnedCapture(Point location)
    {
        var capture=recent;
        var pin=new PinnedImage(capture,location);
        pin.ImageEdited+=delegate(Bitmap edited){
            if(exiting || IsDisposed || recent!=capture)return;
            var updated=(Bitmap)edited.Clone();
            recent.Dispose();
            recent=capture=updated;
        };
        pin.Show();
    }
    void ShowCaptureTranslation(Rectangle bounds,bool restore)
    {
        var window=new CaptureTranslationWindow(recent,bounds,target.SelectedIndex);
        latestTranslation=window;
        string lastSource=source.Text,lastTranslation=translated.Text;
        window.ResultChanged+=delegate(string original,string result){
            if(IsDisposed || latestTranslation!=window || source.Text!=lastSource || translated.Text!=lastTranslation)return;
            source.Text=lastSource=original;
            translated.Text=lastTranslation=result;
            status.Text=result.Length==0?"截图文字已识别":"截图翻译完成";
        };
        window.FormClosed+=delegate {
            if(latestTranslation!=window)return;
            latestTranslation=null;
            if(restore && !exiting && !IsDisposed && !busy)Reveal();
        };
        window.Show();
        window.ReadText(RecognizeImageAsync);
    }
    static async Task<string> RecognizeImageAsync(Bitmap image)
    {
        string path=Path.Combine(Path.GetTempPath(),"PicLens-"+Guid.NewGuid().ToString("N")+".png");
        try{
            image.Save(path,ImageFormat.Png);
            return await Task.Run(()=>Recognize(path));
        }finally{if(File.Exists(path))File.Delete(path);}
    }
    static string Recognize(string path)
    {
        string script;
        using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("ocr.ps1"))) script=reader.ReadToEnd();
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) {
            CreateNoWindow=true, UseShellExecute=false, RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8 };
        info.EnvironmentVariables["CAPTURE_OCR_FILE"]=path;
        using(var process=Process.Start(info))
        {
            var output=process.StandardOutput.ReadToEndAsync();
            var errors=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(60000)) { process.Kill(); process.WaitForExit(); throw new Exception("识别超时，请缩小选区后重试。"); }
            if(process.ExitCode!=0) throw new Exception(errors.Result.Trim());
            return output.Result.Trim();
        }
    }
    void Report(Exception ex) { status.Text="操作失败"; MessageBox.Show(this,ex.Message,"截图台",MessageBoxButtons.OK,MessageBoxIcon.Information); }
    void Copy(string value)
    {
        if(value.Length==0) { status.Text="没有可复制的文字"; return; }
        try { Clipboard.SetText(value); status.Text="文字已复制"; } catch(Exception ex) { Report(ex); }
    }
    void SaveImage()
    {
        if(recent==null || busy || configuring || preparingRecording || recordingOptionsOpen || exiting)return;
        try{
            string path=screenshots.Save(recent);
            string name=Path.GetFileName(path);
            status.Text="截图已保存 · "+name;
            if(screenshots.ShowSaveNotice)tray.ShowBalloonTip(1800,"截图已保存",name,ToolTipIcon.Info);
        }catch(Exception ex){
            status.Text="截图保存失败 · "+ex.Message;
            if(!Visible || WindowState==FormWindowState.Minimized)
                tray.ShowBalloonTip(3500,"截图保存失败",ex.Message,ToolTipIcon.Error);
        }
    }
    void SaveImageAs()
    {
        if(recent==null || busy || configuring || preparingRecording || recordingOptionsOpen || exiting)return;
        SetBusy(true);
        try{
            using(var dialog=new SaveFileDialog {Filter="PNG 图像|*.png",FileName="截图-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png",
                InitialDirectory=screenshots.Folder}){
                var result=Visible && WindowState!=FormWindowState.Minimized?dialog.ShowDialog(this):dialog.ShowDialog();
                if(result==DialogResult.OK && !exiting){
                    recent.Save(dialog.FileName,ImageFormat.Png);
                    status.Text="截图已保存";
                }
            }
        }catch(Exception ex){Report(ex);}
        finally{if(!IsDisposed)SetBusy(false);}
    }
    async Task Translate()
    {
        string input=source.Text.Trim();
        if(input.Length==0){status.Text="请先截图识别或输入原文";return;}
        int src=from.SelectedIndex==0?TextTranslation.Detect(input):from.SelectedIndex-1;
        int dest=target.SelectedIndex;
        if(src<0){status.Text="请选择原文语言后翻译。";return;}
        translated.Clear();
        status.Text="正在翻译…";
        translated.Text=await TextTranslation.TranslateAsync(input,src,dest,CancellationToken.None);
        status.Text=src==dest?"原文与目标语言相同":"翻译完成";
    }
}
