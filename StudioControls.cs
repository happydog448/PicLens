using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal static class Studio
{
    internal static readonly string ChineseFamily=InstalledFamily("Noto Sans SC","Microsoft YaHei UI");
    internal static readonly string LatinFamily=InstalledFamily("Segoe UI Variable Text","Segoe UI");
    internal static readonly Font Small=new Font(ChineseFamily,8.5f);
    internal static readonly Font Body=new Font(ChineseFamily,9.5f);
    internal static readonly Font Strong=new Font(ChineseFamily,10f,FontStyle.Bold);
    internal static readonly Font CardTitle=new Font(ChineseFamily,13f,FontStyle.Bold);
    internal static readonly Font Title=new Font(ChineseFamily,20f,FontStyle.Bold);
    internal static readonly Font Wordmark=new Font(LatinFamily,16f,FontStyle.Bold);
    internal static readonly Font KeyFont=new Font(LatinFamily,9f);
    internal static readonly Font LatinBody=new Font(LatinFamily,9.5f);
    static readonly Dictionary<Font,Font> LatinVariants=new Dictionary<Font,Font>{
        {Small,new Font(LatinFamily,Small.Size)}, {Body,LatinBody},
        {Strong,new Font(LatinFamily,Strong.Size,Strong.Style)},
        {CardTitle,new Font(LatinFamily,CardTitle.Size,CardTitle.Style)},
        {Title,new Font(LatinFamily,Title.Size,Title.Style)}
    };
    const TextFormatFlags TextFlags=TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|
        TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
    static string InstalledFamily(string preferred,string fallback)
    {
        using(var font=new Font(preferred,9))return font.Name==preferred?preferred:fallback;
    }
    internal static bool IsEastAsian(char c)
    {
        return (c>='\u2e80' && c<='\u9fff') || (c>='\uac00' && c<='\ud7af') || (c>='\uf900' && c<='\ufaff') ||
            (c>='\uff00' && c<='\uffef');
    }
    internal static float Scale(Graphics g){return g.DpiX/96f;}
    internal static int Px(float value,float scale){return (int)Math.Round(value*scale);}
    internal static Rectangle Box(float x,float y,float w,float h,float s)
    {
        return new Rectangle(Px(x,s),Px(y,s),Math.Max(0,Px(w,s)),Math.Max(0,Px(h,s)));
    }
    internal static void Text(Graphics g,string text,Font font,Rectangle bounds,Color color,TextFormatFlags align)
    {
        if(bounds.Width<=0 || bounds.Height<=0)return;
        Font latin;
        if(!LatinVariants.TryGetValue(font,out latin) || text.Length==0){
            TextRenderer.DrawText(g,text,font,bounds,color,align|TextFlags);
            return;
        }
        var parts=new List<Tuple<string,Font,int>>();
        int start=0,total=0;
        while(start<text.Length){
            bool eastAsian=IsEastAsian(text[start]);
            int end=start+1;
            while(end<text.Length && IsEastAsian(text[end])==eastAsian)end++;
            string run=text.Substring(start,end-start);
            var face=eastAsian?font:latin;
            int width=TextRenderer.MeasureText(g,run,face,Size.Empty,TextFlags).Width;
            parts.Add(Tuple.Create(run,face,width));
            total+=width;
            start=end;
        }
        if(parts.Count==1 || total>bounds.Width){
            TextRenderer.DrawText(g,text,parts.Count==1?parts[0].Item2:font,bounds,color,align|TextFlags);
            return;
        }
        int x=bounds.X+((align&TextFormatFlags.Right)!=0?bounds.Width-total:
            (align&TextFormatFlags.HorizontalCenter)!=0?(bounds.Width-total)/2:0);
        foreach(var part in parts){
            TextRenderer.DrawText(g,part.Item1,part.Item2,new Rectangle(x,bounds.Y,part.Item3,bounds.Height),color,TextFlags);
            x+=part.Item3;
        }
    }
    internal static void Tile(Graphics g,RectangleF rect,float radius,Color fill,Color edge)
    {
        if(rect.Width<1 || rect.Height<1)return;
        using(var shape=Skin.Round(rect,radius)){
            if(fill!=Color.Empty)using(var brush=new SolidBrush(fill))g.FillPath(brush,shape);
            if(edge!=Color.Empty)using(var pen=new Pen(edge,Math.Max(1,Scale(g))))g.DrawPath(pen,shape);
        }
    }
    internal static void Symbol(Graphics g,string symbol,Rectangle box,Color color,float points)
    {
        using(var icon=new Font("Segoe MDL2 Assets",points))
            Text(g,symbol,icon,box,color,TextFormatFlags.HorizontalCenter);
    }
    internal static void KeysText(Graphics g,string text,Rectangle area,bool dark,bool alignRight=true)
    {
        if(text.Length==0 || area.Width<=0)return;
        float s=Scale(g);
        Color ink=dark?Skin.Highlight:Skin.Muted;
        Color surface=dark?Color.FromArgb(67,65,81):Skin.Paper;
        Color edge=dark?Color.FromArgb(98,94,119):Skin.Line;
        string[] keys=text.Split(new[]{" + "},StringSplitOptions.None);
        int gap=Px(3,s),pad=Px(5,s),height=Px(21,s),total=-gap;
        var widths=new int[keys.Length];
        for(int i=0;i<keys.Length;i++){
            widths[i]=Math.Max(height,TextRenderer.MeasureText(g,keys[i],KeyFont,Size.Empty,TextFormatFlags.NoPadding).Width+2*pad);
            total+=widths[i]+gap;
        }
        if(total>area.Width){
            Text(g,text.Replace(" + ","+"),Small,area,ink,alignRight?TextFormatFlags.Right:TextFormatFlags.Left);
            return;
        }
        int x=alignRight?area.Right-total:area.Left,y=area.Y+(area.Height-height)/2;
        for(int i=0;i<keys.Length;i++){
            var r=new Rectangle(x,y,widths[i]-1,height-1);
            Tile(g,r,4*s,surface,edge);
            Text(g,keys[i],KeyFont,r,ink,TextFormatFlags.HorizontalCenter);
            x+=widths[i]+gap;
        }
    }
    internal static void BrandArt(Graphics g,RectangleF bounds)
    {
        float size=Math.Min(bounds.Width*.7f,bounds.Height*.75f);
        if(size<=0)return;
        Skin.Mark(g,new RectangleF(bounds.X+(bounds.Width-size)/2,bounds.Y+(bounds.Height-size)/2,size,size));
    }
    internal static Label Label(string text,Font font,Color color)
    {
        return new StudioLabel {Text=text,Font=font,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,
            AutoEllipsis=true,Margin=Padding.Empty,BackColor=Color.Transparent};
    }
}

internal sealed class StudioLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if(!AutoEllipsis){base.OnPaint(e);return;}
        var align=TextAlign==ContentAlignment.MiddleRight?TextFormatFlags.Right:
            TextAlign==ContentAlignment.MiddleCenter?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left;
        Studio.Text(e.Graphics,Text,Font,ClientRectangle,ForeColor,align);
    }
}

internal class Surface : Panel
{
    internal Surface(){BackColor=Color.White;DoubleBuffered=true;ResizeRedraw=true;Margin=Padding.Empty;}
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.Clear(Parent==null?Skin.Paper:Parent.BackColor);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float s=Studio.Scale(g);
        Studio.Tile(g,new RectangleF(.5f*s,.5f*s,Width-s,Height-s),12*s,BackColor,Skin.Line);
    }
}

internal sealed class Brand : Control
{
    internal Brand(){DoubleBuffered=true;AccessibleRole=AccessibleRole.StaticText;AccessibleName="PicLens";Margin=Padding.Empty;}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;float s=Studio.Scale(g);
        int d=Math.Min(Height,Studio.Px(30,s));
        Skin.Mark(g,new RectangleF(0,(Height-d)/2f,d,d));
        int x=d+Studio.Px(9,s);
        Studio.Text(g,"PicLens",Studio.Wordmark,new Rectangle(x,0,Width-x,Height),Skin.Ink,TextFormatFlags.Left);
    }
}

internal enum ButtonLook {Primary,Outline,Quiet,Selected}

internal class StudioButton : Button
{
    internal string Symbol;
    internal ButtonLook Look;
    protected bool Hovered,Pressed;
    internal StudioButton(string text,ButtonLook look)
    {
        Text=text;Look=look;Font=Studio.Body;Cursor=Cursors.Hand;
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
        DoubleBuffered=true;ResizeRedraw=true;Margin=new Padding(3);
        BackColor=look==ButtonLook.Primary?Skin.Accent:Color.White;
        ForeColor=look==ButtonLook.Primary?Color.White:Skin.Ink;
    }
    public override Size GetPreferredSize(Size proposed)
    {
        using(var g=Graphics.FromHwnd(IntPtr.Zero)){
            float s=Studio.Scale(g);
            var size=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding);
            return new Size(size.Width+Studio.Px(Symbol==null?22:45,s),Math.Max(size.Height+Studio.Px(8,s),Studio.Px(30,s)));
        }
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Hovered=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Hovered=Pressed=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);Pressed=e.Button==MouseButtons.Left;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Pressed=false;Invalidate();}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected void FocusFrame(Graphics g)
    {
        if(Focused && ShowFocusCues){
            float s=Studio.Scale(g);
            var r=new RectangleF(3*s,3*s,Width-6*s,Height-6*s);
            Studio.Tile(g,r,5*s,Color.Empty,Look==ButtonLook.Primary?Skin.Highlight:Skin.Accent);
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;float s=Studio.Scale(g);
        Color parent=Parent==null?Skin.Paper:Parent.BackColor;
        Color fill=Look==ButtonLook.Quiet?parent:Look==ButtonLook.Selected?Skin.Rail:BackColor;
        Color ink=Look==ButtonLook.Selected?Skin.Accent:ForeColor;
        if(!Enabled){fill=Look==ButtonLook.Quiet?parent:Look==ButtonLook.Primary?Skin.Rail:Skin.Paper;ink=Skin.Muted;}
        else if(Pressed || Hovered)fill=Look==ButtonLook.Primary || fill==Skin.Accent?ControlPaint.Dark(fill,Pressed?.22f:.10f):
            Pressed?Skin.Line:Skin.Rail;
        g.Clear(parent);g.SmoothingMode=SmoothingMode.AntiAlias;
        Studio.Tile(g,new RectangleF(.5f*s,.5f*s,Width-s,Height-s),7*s,fill,Look==ButtonLook.Outline?Skin.Line:Color.Empty);
        if(Symbol==null)Studio.Text(g,Text,Font,ClientRectangle,ink,TextFormatFlags.HorizontalCenter);
        else{
            int icon=Studio.Px(18,s),gap=Text.Length==0?0:Studio.Px(6,s);
            int textWidth=Math.Min(TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding).Width,Math.Max(0,Width-icon-gap));
            int x=(Width-icon-gap-textWidth)/2;
            Studio.Symbol(g,Symbol,new Rectangle(x,0,icon,Height),ink,11);
            Studio.Text(g,Text,Font,new Rectangle(x+icon+gap,0,textWidth,Height),ink,TextFormatFlags.Left);
        }
        FocusFrame(g);
    }
}

internal sealed class ActionCard : StudioButton
{
    internal static readonly string[] Symbols={"\uE722","\uE8C1","\uE77F","\uE718","\uE714"};
    static readonly Color[] tones={Skin.Highlight,Skin.Accent,Skin.Accent,Skin.Accent,Skin.Accent};
    readonly int id;
    internal ActionCard(int action):base("",action==0?ButtonLook.Primary:ButtonLook.Outline)
    {
        id=action;AccessibleName=Shortcuts.Names[id];
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;float s=Studio.Scale(g),w=Width/s,h=Height/s;
        if(w<4 || h<4)return;
        g.Clear(Parent==null?Skin.Paper:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
        bool hero=id==Shortcuts.CaptureIndex, compact=id>=Shortcuts.ClipboardIndex;
        Color fill=hero?(Hovered?Color.FromArgb(56,54,71):Skin.Graphite):Hovered?Skin.Paper:Color.White;
        if(Pressed && Enabled)fill=ControlPaint.Dark(fill,.06f);
        Color ink=Enabled?(hero?Color.White:Skin.Ink):Skin.Muted;
        var r=new RectangleF(s/2,s/2,Width-s,Height-s);
        Studio.Tile(g,r,(compact?8:12)*s,fill,hero || compact?Color.Empty:Skin.Line);
        string[] parts=Text.Split('\n');
        string title=parts[0],keys=parts.Length>1?parts[1]:"";
        if(hero){
            float artWidth=Math.Min(155,Math.Max(0,w-151));
            Studio.BrandArt(g,new RectangleF((w-artWidth-5)*s,3*s,artWidth*s,(h-6)*s));
            Studio.Symbol(g,Symbols[id],Studio.Box(16,13,23,23,s),Skin.Highlight,15);
            Studio.Text(g,title,Studio.CardTitle,Studio.Box(16,h-59,w-30,27,s),ink,TextFormatFlags.Left);
            var tip=Studio.Box(17,h-30,w-30,18,s);
            Studio.Text(g,"框选并复制到剪贴板",Studio.Small,tip,Skin.Highlight,TextFormatFlags.Left);
            var keyArea=Studio.Box(44,10,Math.Max(56,w-artWidth-48),28,s);
            Studio.KeysText(g,keys,keyArea,true,false);
        }else if(!compact){
            Color tint=Skin.Rail;
            var tile=Studio.Box(15,13,30,30,s);
            Studio.Tile(g,tile,8*s,tint,Color.Empty);
            if(id==1){
                Studio.Text(g,"译",Studio.Strong,tile,tones[id],TextFormatFlags.HorizontalCenter);
            }else Studio.Symbol(g,Symbols[id],tile,tones[id],13);
            Studio.KeysText(g,keys,Studio.Box(49,13,w-64,30,s),false);
            Studio.Text(g,title,Studio.CardTitle,Studio.Box(15,h-59,w-30,27,s),ink,TextFormatFlags.Left);
            Studio.Text(g,"识别、提取或翻译选区文字",Studio.Small,
                Studio.Box(16,h-30,w-30,18,s),Skin.Muted,TextFormatFlags.Left);
        }else{
            Studio.Symbol(g,Symbols[id],Studio.Box(12,0,20,h,s),Enabled?tones[id]:ink,12);
            int label=TextRenderer.MeasureText(g,title,Studio.Body,Size.Empty,TextFormatFlags.NoPadding).Width;
            Studio.Text(g,title,Studio.Body,new Rectangle(Studio.Px(39,s),0,label,Height),ink,TextFormatFlags.Left);
            float start=45+label/s;
            Studio.KeysText(g,keys,Studio.Box(start,0,w-start-12,h,s),false);
        }
        FocusFrame(g);
    }
}
internal sealed class LanguageBox : ComboBox
{
    internal LanguageBox()
    {
        DropDownStyle=ComboBoxStyle.DropDownList;FlatStyle=FlatStyle.Flat;
        Font=Studio.Body;BackColor=Color.White;ForeColor=Skin.Ink;Cursor=Cursors.Hand;
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg!=0x000f && m.Msg!=0x0318)return;
        using(var g=m.Msg==0x0318 && m.WParam!=IntPtr.Zero?Graphics.FromHdc(m.WParam):CreateGraphics()){
            float s=Studio.Scale(g);
            g.Clear(Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;
            Studio.Tile(g,new RectangleF(.5f*s,.5f*s,Width-s,Height-s),5*s,Skin.Paper,
                Focused?Skin.Accent:Skin.Line);
            Studio.Text(g,Text,Font,new Rectangle(Studio.Px(8,s),0,Width-Studio.Px(27,s),Height),Enabled?Skin.Ink:Skin.Muted,TextFormatFlags.Left);
            float x=Width-12*s,y=Height/2f;
            using(var pen=new Pen(Skin.Muted,1.3f*s))
                g.DrawLines(pen,new[]{new PointF(x-3*s,y-1.5f*s),new PointF(x,y+1.5f*s),new PointF(x+3*s,y-1.5f*s)});
        }
    }
}

internal sealed class PlainEditor : RichTextBox
{
    internal PlainEditor()
    {
        Multiline=true;BorderStyle=BorderStyle.None;BackColor=Color.White;ForeColor=Skin.Ink;
        Font=Studio.LatinBody;DetectUrls=false;ScrollBars=RichTextBoxScrollBars.Vertical;
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTextFonts();
    }
    public override string Text
    {
        get {return base.Text;}
        set {base.Text=value;if(IsHandleCreated)ApplyTextFonts();}
    }
    void ApplyTextFonts()
    {
        string text=base.Text;
        if(text.Length==0)return;
        int selectionStart=SelectionStart,selectionLength=SelectionLength;
        for(int start=0;start<text.Length;){
            bool eastAsian=Studio.IsEastAsian(text[start]);
            int end=start+1;
            while(end<text.Length && Studio.IsEastAsian(text[end])==eastAsian)end++;
            Select(start,end-start);
            SelectionFont=eastAsian?Studio.Body:Studio.LatinBody;
            start=end;
        }
        Select(selectionStart,selectionLength);
        ClearUndo();
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x302 && !ReadOnly){
            var plain=DataFormats.GetFormat(DataFormats.UnicodeText);
            if(CanPaste(plain))Paste(plain);
            return;
        }
        base.WndProc(ref m);
    }
}

internal sealed class EditorPane : Panel
{
    readonly Label name,count,hint;
    readonly ComboBox language;
    readonly PlainEditor editor;
    readonly Button copy;
    internal EditorPane(bool output,PlainEditor box,ComboBox picker,Button copyButton)
    {
        BackColor=Color.White;
        editor=box;language=picker;copy=copyButton;
        name=Studio.Label(output?"译文":"原文",Studio.Strong,Skin.Ink);
        count=Studio.Label("0 字",Studio.Small,Skin.Muted);
        hint=Studio.Label(output?"译文会显示在这里":"输入或粘贴文字，也可以从截图中提取",Studio.Body,Skin.Muted);
        hint.TextAlign=ContentAlignment.TopLeft;hint.AutoEllipsis=false;hint.Cursor=Cursors.IBeam;
        hint.Click+=delegate {editor.Focus();};
        Controls.AddRange(new Control[]{name,language,editor,copy,count,hint});
        hint.BringToFront();
        editor.ReadOnly=output;
        editor.AccessibleName=output?"译文":"识别文字或输入原文";
        language.AccessibleName=output?"目标语言":"原文语言";
        copy.AccessibleName=output?"复制译文":"复制原文";
        editor.TextChanged+=delegate {
            count.Text=editor.TextLength.ToString("N0")+" 字";
            copy.Enabled=editor.TextLength>0;UpdateHint();
        };
        editor.GotFocus+=delegate {UpdateHint();};
        editor.LostFocus+=delegate {UpdateHint();};
        copy.Enabled=false;
    }
    void UpdateHint(){hint.Visible=editor.TextLength==0 && (!editor.Focused || editor.ReadOnly);}
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if(hint==null || Width<=0 || Height<=0)return;
        using(var g=CreateGraphics()){
            float s=Studio.Scale(g);Func<int,int> px=n=>Studio.Px(n,s);
            int p=px(15),head=px(42),foot=px(32);
            name.SetBounds(p,0,px(54),head);
            language.SetBounds(Width-p-px(95),(head-language.Height)/2,px(95),language.Height);
            editor.SetBounds(p,head+px(5),Math.Max(1,Width-2*p),Math.Max(1,Height-head-foot-px(7)));
            hint.Bounds=editor.Bounds;
            count.SetBounds(p,Height-foot,Width/2,foot);
            copy.SetBounds(Width-p-px(65),Height-foot,px(65),foot-px(2));
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        float s=Studio.Scale(e.Graphics);
        using(var line=new Pen(Skin.Line))
            e.Graphics.DrawLine(line,Studio.Px(15,s),Studio.Px(42,s),Width-Studio.Px(15,s),Studio.Px(42,s));
    }
}

internal sealed class AboutBanner : Control
{
    internal AboutBanner(){DoubleBuffered=true;ResizeRedraw=true;AccessibleName="PicLens 截图台";}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;float s=Studio.Scale(g);g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Skin.Paper);
        Studio.Tile(g,new RectangleF(0,0,Width-1,Height-1),12*s,Skin.Graphite,Color.Empty);
        Studio.BrandArt(g,new RectangleF(Width*.51f,0,Width*.48f,Height));
        using(var title=new Font(Studio.LatinFamily,24,FontStyle.Bold))
            Studio.Text(g,"PicLens",title,Studio.Box(19,Height/s/2-34,175,46,s),Color.White,TextFormatFlags.Left);
        Studio.Text(g,"截图台",Studio.Strong,Studio.Box(21,Height/s/2+10,140,24,s),Skin.Highlight,TextFormatFlags.Left);
    }
}

internal sealed class HelpDialog : StudioWindow
{
    static readonly string[] descriptions={
        "拖动框选后，截图会复制到剪贴板。按 Esc 取消。",
        "框选识别文字，可查看译文、对照原文或提取文字。",
        "查看本次运行中复制过的文本、图像和文件，支持分类、搜索、置顶和删除。双击重新复制。",
        "框选后将图片置顶。右键可标注、裁剪或保存。",
        "录制整个屏幕或选区，结束后保存为 MP4。",
        "关闭主面板后，双击系统托盘图标也能重新打开。",
        "快捷键将最近一次截图保存为 PNG，目录可在设置中更改。「另存为」可单独选位置。"
    };
    readonly Panel viewport=new Panel {AutoScroll=true};
    readonly Panel content=new Panel();
    readonly AboutBanner banner=new AboutBanner();
    readonly Label overview=Paragraph("PicLens 是一款 Windows 工具，集合了截图、文字识别与翻译、悬浮贴图、剪贴板历史和录屏。",Skin.Ink);
    readonly Label guideTitle=Studio.Label("功能与当前快捷键",Studio.CardTitle,Skin.Ink);
    readonly Label shortcutHint=Studio.Label("可在设置中修改",Studio.Small,Skin.Muted);
    readonly Surface guide=new Surface(),data=new Surface();
    readonly Label dataTitle=Studio.Label("本地数据与在线服务",Studio.Strong,Skin.Ink);
    readonly Label dataText=Paragraph("文字识别使用 Windows 本地 OCR。\n截图翻译会在识别后尝试翻译。在线翻译会将原文发送给 MyMemory。\n剪贴板历史只保留在本次运行期间，退出应用后清除。",Skin.Muted);
    readonly StudioButton close=new StudioButton("关闭",ButtonLook.Primary){DialogResult=DialogResult.OK};
    readonly Label[] names=new Label[Shortcuts.GlobalCount],keys=new Label[Shortcuts.GlobalCount],details=new Label[Shortcuts.GlobalCount];
    readonly Panel[] separators=new Panel[Shortcuts.GlobalCount-1];

    internal HelpDialog(Func<int,string> shortcutStatus)
    {
        Text="使用帮助 · PicLens";
        StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
        AutoScaleMode=AutoScaleMode.None;
        Controls.AddRange(new Control[]{viewport,close});
        viewport.Controls.Add(content);
        shortcutHint.TextAlign=ContentAlignment.MiddleRight;
        content.Controls.AddRange(new Control[]{banner,overview,guideTitle,shortcutHint,guide,data});
        data.Controls.AddRange(new Control[]{dataTitle,dataText});
        for(int i=0;i<names.Length;i++){
            names[i]=Studio.Label(Shortcuts.Names[i],Studio.Strong,Skin.Ink);
            keys[i]=Studio.Label(shortcutStatus(i),Studio.Small,Skin.Accent);
            keys[i].TextAlign=ContentAlignment.MiddleRight;
            details[i]=Paragraph(descriptions[i],Skin.Muted);
            guide.Controls.AddRange(new Control[]{names[i],keys[i],details[i]});
            if(i<separators.Length){
                separators[i]=new Panel {BackColor=Skin.Line};
                guide.Controls.Add(separators[i]);
            }
        }
        Activated+=delegate {
            for(int i=0;i<keys.Length;i++)keys[i].Text=shortcutStatus(i);
        };
        AcceptButton=CancelButton=close;
    }

    static Label Paragraph(string text,Color color)
    {
        return new Label {Text=text,Font=Studio.Body,ForeColor=color,BackColor=Color.Transparent,UseMnemonic=false};
    }
    static int PlaceParagraph(Graphics g,Label label,int x,int y,int width)
    {
        int height=TextRenderer.MeasureText(g,label.Text,label.Font,new Size(width,int.MaxValue),
            TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl|TextFormatFlags.NoPrefix).Height;
        label.SetBounds(x,y,width,height);
        return label.Bottom;
    }
    int ArrangeContent(Graphics g,int width,float scale)
    {
        Func<int,int> px=value=>Studio.Px(value,scale);
        int inset=px(14),inner=width-2*inset;
        banner.SetBounds(0,0,width,px(94));
        int y=PlaceParagraph(g,overview,0,banner.Bottom+px(11),width);
        guideTitle.SetBounds(0,y+px(9),width-px(108),px(26));
        shortcutHint.SetBounds(guideTitle.Right,guideTitle.Top,px(108),guideTitle.Height);
        y=px(3);
        for(int i=0;i<names.Length;i++){
            int nameWidth=px(130);
            names[i].SetBounds(inset,y+px(4),nameWidth,px(20));
            keys[i].SetBounds(inset+nameWidth,names[i].Top,inner-nameWidth,px(20));
            y=PlaceParagraph(g,details[i],inset,names[i].Bottom,inner)+px(6);
            if(i<separators.Length)separators[i].SetBounds(inset,y,inner,1);
        }
        guide.SetBounds(0,guideTitle.Bottom+px(4),width,y+px(3));
        dataTitle.SetBounds(inset,px(6),inner,px(23));
        y=PlaceParagraph(g,dataText,inset,dataTitle.Bottom,inner)+px(10);
        data.SetBounds(0,guide.Bottom+px(10),width,y);
        return data.Bottom;
    }
    void SizeContent(Rectangle work)
    {
        using(var g=CreateGraphics()){
            float scale=Studio.Scale(g);
            Func<int,int> px=value=>Studio.Px(value,scale);
            var frame=SizeFromClientSize(Size.Empty);
            int width=Math.Min(px(620),work.Width-frame.Width-px(16));
            int maxHeight=work.Height-frame.Height-px(16);
            int inset=px(16),footer=px(48),contentWidth=width-2*inset;
            int contentHeight=ArrangeContent(g,contentWidth,scale);
            if(contentHeight+2*inset+footer>maxHeight){
                contentWidth-=Math.Max(px(20),SystemInformation.VerticalScrollBarWidth);
                contentHeight=ArrangeContent(g,contentWidth,scale);
            }
            ClientSize=new Size(width,Math.Min(maxHeight,contentHeight+2*inset+footer));
            viewport.SetBounds(0,0,width,ClientSize.Height-footer);
            close.SetBounds(width-inset-px(88),viewport.Bottom+px(5),px(88),px(33));
            var scroll=viewport.AutoScrollPosition;
            content.SetBounds(inset,scroll.Y+inset,contentWidth,contentHeight);
            viewport.AutoScrollMinSize=new Size(0,contentHeight+2*inset);
        }
    }
    protected override void OnLoad(EventArgs e)
    {
        var work=Screen.FromControl(Owner??this).WorkingArea;
        SizeContent(work);
        var anchor=Owner==null?work:Owner.Bounds;
        Location=new Point(Math.Max(work.Left,Math.Min(work.Right-Width,anchor.Left+(anchor.Width-Width)/2)),
            Math.Max(work.Top,Math.Min(work.Bottom-Height,anchor.Top+(anchor.Height-Height)/2)));
        base.OnLoad(e);
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg==0x02e0 && IsHandleCreated)BeginInvoke((Action)(()=>SizeContent(Screen.FromControl(this).WorkingArea)));
    }
}
