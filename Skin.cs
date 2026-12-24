using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Skin
{
    internal static readonly Color Ink=Color.FromArgb(39,39,47), Muted=Color.FromArgb(98,98,113),
        Accent=Color.FromArgb(93,83,137), Paper=Color.FromArgb(246,246,249), Rail=Color.FromArgb(236,235,244),
        Line=Color.FromArgb(221,220,230), Graphite=Color.FromArgb(43,42,54), Highlight=Color.FromArgb(221,214,252);
    static readonly Bitmap Logo=LoadLogo();

    static Bitmap LoadLogo()
    {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("PicLens.ico"))
        using(var icon=new Icon(stream,128,128))return icon.ToBitmap();
    }
    internal static Button Button(string text, bool primary)
    {
        return new StudioButton(text,primary?ButtonLook.Primary:ButtonLook.Outline) {AutoSize=true};
    }
    internal static Image Glyph(string symbol,int size,Color color)
    {
        using(var screen=Graphics.FromHwnd(IntPtr.Zero))size=(int)Math.Round(size*screen.DpiX/96f);
        var image=new Bitmap(size,size);
        using(var g=Graphics.FromImage(image))
        using(var font=new Font("Segoe MDL2 Assets",size*.72f,GraphicsUnit.Pixel))
        using(var brush=new SolidBrush(color))
        using(var fmt=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString(symbol,font,brush,new RectangleF(0,0,size,size),fmt);
        }
        return image;
    }
    internal static GraphicsPath Round(RectangleF r,float radius)
    {
        var path=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    internal static void Mark(Graphics g,RectangleF box)
    {
        if(box.Width<=0 || box.Height<=0)return;
        var state=g.Save();
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(Logo,box);
        g.Restore(state);
    }
}

internal static class WindowChrome
{
    internal static readonly Color Border=Skin.Line;
    const int CornerPreference=33, BorderColor=34, CaptionColor=35, TextColor=36,
        SquareCorners=1, RoundCorners=2, NoBorder=-2;

    [StructLayout(LayoutKind.Sequential)]
    struct Margins { internal int Left,Right,Top,Bottom; }
    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr window,ref Margins margins);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);

    internal static void Apply(IntPtr window,bool extendFrame,bool rounded=true)
    {
        if(extendFrame){
            int inset=rounded?1:0;
            var frame=new Margins {Left=inset,Right=inset,Top=inset,Bottom=inset};
            DwmExtendFrameIntoClientArea(window,ref frame);
        }
        int corner=rounded?RoundCorners:SquareCorners;
        DwmSetWindowAttribute(window,CornerPreference,ref corner,sizeof(int));
        int border=rounded?ColorTranslator.ToWin32(Border):NoBorder;
        DwmSetWindowAttribute(window,BorderColor,ref border,sizeof(int));
    }
    internal static void TintCaption(IntPtr window)
    {
        Apply(window,false);
        int caption=ColorTranslator.ToWin32(Skin.Paper),text=ColorTranslator.ToWin32(Skin.Ink);
        DwmSetWindowAttribute(window,CaptionColor,ref caption,sizeof(int));
        DwmSetWindowAttribute(window,TextColor,ref text,sizeof(int));
    }
}

internal class StudioWindow : Form
{
    internal StudioWindow()
    {
        Font=Studio.Body;
        BackColor=Skin.Paper;
        ForeColor=Skin.Ink;
        Icon=Icon.ExtractAssociatedIcon(typeof(StudioWindow).Assembly.Location);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowChrome.TintCaption(Handle);
    }
}

internal sealed class StudioToolbar : ToolStrip
{
    internal StudioToolbar()
    {
        GripStyle=ToolStripGripStyle.Hidden;
        Font=Studio.Body;
        BackColor=Skin.Paper;
        ForeColor=Skin.Ink;
        Padding=new Padding(5,3,5,3);
        Renderer=new ToolbarRenderer();
    }

    sealed class ToolbarRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Skin.Paper);}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){}
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var button=(ToolStripButton)e.Item;
            if(!button.Selected && !button.Checked && !button.Pressed)return;
            float scale=Studio.Scale(e.Graphics);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            Studio.Tile(e.Graphics,new RectangleF(scale,scale,button.Width-2*scale,button.Height-2*scale),
                5*scale,button.Pressed?Skin.Line:Skin.Rail,button.Checked?Skin.Line:Color.Empty);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor=e.Item.Enabled?Skin.Ink:Skin.Muted;
            base.OnRenderItemText(e);
        }
    }
}

internal sealed class PopupMenu : ContextMenuStrip
{
    readonly List<Image> icons=new List<Image>();

    internal PopupMenu()
    {
        Font=Studio.Body;
        ForeColor=Skin.Ink;
        BackColor=Color.White;
        DropShadowEnabled=true;
        Padding=new Padding(7,6,7,6);
        Renderer=new PopupRenderer();
        using(var graphics=Graphics.FromHwnd(IntPtr.Zero)){
            int size=(int)Math.Round(18*graphics.DpiX/96f);
            ImageScalingSize=new Size(size,size);
        }
    }

    internal ToolStripMenuItem AddAction(string title,string symbol,EventHandler action)
    {
        var icon=Skin.Glyph(symbol,18,Skin.Muted);
        icons.Add(icon);
        var item=new ToolStripMenuItem(title,icon,action){Padding=new Padding(3,5,10,5)};
        Items.Add(item);
        return item;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        WindowChrome.Apply(Handle,false);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if(disposing){
            foreach(var icon in icons)icon.Dispose();
            icons.Clear();
        }
    }

    sealed class PopupRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Color.White);}
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e){}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var size=e.ToolStrip.ClientSize;
            if(size.Width<2 || size.Height<2)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var frame=Skin.Round(new RectangleF(.5f,.5f,size.Width-1,size.Height-1),8*e.Graphics.DpiX/96f))
            using(var pen=new Pen(WindowChrome.Border))e.Graphics.DrawPath(pen,frame);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(!e.Item.Selected || !e.Item.Enabled)return;
            var rect=new RectangleF(1,0,e.Item.Width-2,e.Item.Height);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var highlight=Skin.Round(rect,6*e.Graphics.DpiX/96f))
            using(var fill=new SolidBrush(Skin.Rail))e.Graphics.FillPath(fill,highlight);
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y=e.Item.Height/2;
            using(var pen=new Pen(Skin.Line))e.Graphics.DrawLine(pen,5,y,e.Item.Width-5,y);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor=(e.TextFormat&TextFormatFlags.Right)!=0?Skin.Muted:Skin.Ink;
            base.OnRenderItemText(e);
        }
    }
}

