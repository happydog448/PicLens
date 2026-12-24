using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ImageTools
{
    internal static void Draw(Graphics g, Bitmap bitmap, RectangleF destination)
    {
        if(destination.Width==bitmap.Width && destination.Height==bitmap.Height){
            g.DrawImageUnscaled(bitmap,(int)Math.Round(destination.X),(int)Math.Round(destination.Y));
            return;
        }
        g.InterpolationMode=destination.Width>=bitmap.Width ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        using(var edges=new ImageAttributes()){
            edges.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(bitmap,Rectangle.Round(destination),0,0,bitmap.Width,bitmap.Height,GraphicsUnit.Pixel,edges);
        }
    }

    internal static void SavePng(IWin32Window owner,Bitmap picture)
    {
        using(var dialog=new SaveFileDialog {Filter="PNG 图片|*.png",FileName="截图-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png"})
            if(dialog.ShowDialog(owner)==DialogResult.OK)picture.Save(dialog.FileName,ImageFormat.Png);
    }
}

internal sealed class ScreenshotStorage
{
    readonly string settingsPath;
    internal string Folder {get;private set;}
    internal bool ShowSaveNotice {get;private set;}

    internal ScreenshotStorage(string settingsPath)
    {
        this.settingsPath=settingsPath;
        string pictures=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,Environment.SpecialFolderOption.DoNotVerify);
        if(string.IsNullOrEmpty(pictures))
            pictures=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Pictures");
        Folder=Path.Combine(pictures,"PicLens");
        ShowSaveNotice=true;
        try{
            string[] lines=File.ReadAllLines(settingsPath);
            string saved=lines.Length==0?"":lines[0].Trim();
            if(Path.IsPathRooted(saved))Folder=Path.GetFullPath(saved);
            if(lines.Length>1 && lines[1]=="0")ShowSaveNotice=false;
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
    }

    internal void ChangeFolder(string path)
    {
        string fullPath=Path.GetFullPath(path);
        Directory.CreateDirectory(fullPath);
        SaveSettings(fullPath,ShowSaveNotice);
    }

    internal void ChangeSaveNotice(bool value){SaveSettings(Folder,value);}

    void SaveSettings(string folder,bool showNotice)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
        string temporary=settingsPath+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllLines(temporary,new[]{folder,showNotice?"1":"0"});
            if(File.Exists(settingsPath))File.Replace(temporary,settingsPath,null);
            else File.Move(temporary,settingsPath);
            Folder=folder;
            ShowSaveNotice=showNotice;
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    internal string EnsureFolder(){return Directory.CreateDirectory(Folder).FullName;}

    internal string Save(Bitmap image)
    {
        string directory=EnsureFolder();
        string name="截图-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
        string path=Path.Combine(directory,name+".png");
        string temporary=path+".tmp";
        bool created=false;
        try{
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write)){
                created=true;
                image.Save(stream,ImageFormat.Png);
            }
            File.Move(temporary,path);
            created=false;
            return path;
        }finally{if(created)File.Delete(temporary);}
    }
}

internal enum ImageEditTool { Crop, Pen, Rectangle, Arrow, Mosaic }

internal sealed class ImageCanvas : Control
{
    [Flags]
    enum CropEdge { None=0, Left=1, Top=2, Right=4, Bottom=8 }

    internal Bitmap Picture { get; private set; }
    readonly bool cropWithHandles;
    readonly LinkedList<Bitmap> history=new LinkedList<Bitmap>();
    readonly List<Point> stroke=new List<Point>();
    long historyBytes;
    float zoom=1;
    PointF origin;
    Point anchor,last,tip;
    MouseButtons dragButton;
    bool fitToWindow=true;
    Rectangle selection,cropStart;
    Point cropMouseStart;
    CropEdge cropEdges;
    int cropGrip=6;
    ImageEditTool tool;
    internal event Action Changed;
    internal string Info { get {return Picture.Width+" × "+Picture.Height+" px     "+Math.Round(zoom*100)+"%";} }
    internal bool CanCrop {get {return tool==ImageEditTool.Crop && !selection.IsEmpty && (!cropWithHandles || selection!=FullImage);}}
    internal bool CanUndo {get {return history.Count>0;}}
    bool EdgeCropActive {get {return cropWithHandles && tool==ImageEditTool.Crop;}}
    bool UsesImageEdges {get {return tool==ImageEditTool.Crop || tool==ImageEditTool.Mosaic;}}
    Rectangle FullImage {get {return new Rectangle(Point.Empty,Picture.Size);}}
    RectangleF ImageBounds {get {return new RectangleF(origin.X,origin.Y,Picture.Width*zoom,Picture.Height*zoom);}}
    RectangleF CropBounds {get {return new RectangleF(origin.X+selection.X*zoom,origin.Y+selection.Y*zoom,selection.Width*zoom,selection.Height*zoom);}}
    internal ImageCanvas(Bitmap image,bool cropWithHandles=false)
    {
        this.cropWithHandles=cropWithHandles;
        Picture=(Bitmap)image.Clone(); DoubleBuffered=true; ResizeRedraw=true; Dock=DockStyle.Fill;
        BackColor=Skin.Paper; Cursor=Cursors.Cross; TabStop=true;
    }
    void RefreshView(){Invalidate(); if(Changed!=null) Changed();}
    internal void SelectTool(ImageEditTool value)
    {
        if(tool==value)return;
        Capture=false;
        tool=value;
        ResetSelection();
        RefreshView();
    }
    void ResetSelection()
    {
        selection=EdgeCropActive?FullImage:Rectangle.Empty;
        Cursor=EdgeCropActive?Cursors.Default:Cursors.Cross;
    }
    internal void SetView(float factor,int inset)
    {
        fitToWindow=false;
        zoom=factor;
        origin=new PointF(inset,inset);
        cropGrip=Math.Max(6,inset/2);
        RefreshView();
    }
    internal void Fit()
    {
        fitToWindow=true;
        zoom=Math.Min((float)Math.Max(1,Width-24)/Picture.Width,(float)Math.Max(1,Height-24)/Picture.Height);
        CenterImage();
    }
    internal void ActualSize(){fitToWindow=false;zoom=1;CenterImage();}
    void CenterImage(){origin=new PointF((int)Math.Round((Width-Picture.Width*zoom)/2),(int)Math.Round((Height-Picture.Height*zoom)/2)); RefreshView();}
    protected override void OnResize(EventArgs e){base.OnResize(e);if(fitToWindow && Picture!=null && Width>0 && Height>0) Fit();}
    Point ImagePoint(Point screen)
    {
        int inset=UsesImageEdges?0:1;
        return new Point(Math.Min(Picture.Width-inset,Math.Max(0,(int)Math.Round((screen.X-origin.X)/zoom))),
                         Math.Min(Picture.Height-inset,Math.Max(0,(int)Math.Round((screen.Y-origin.Y)/zoom))));
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if(dragButton!=MouseButtons.None)return;
        fitToWindow=false;
        float next=(float)Math.Max(.01,Math.Min(Math.Max(32,zoom),zoom*Math.Pow(1.2,e.Delta/120.0)));
        origin=new PointF(e.X-(e.X-origin.X)*next/zoom,e.Y-(e.Y-origin.Y)*next/zoom);
        zoom=next; RefreshView(); base.OnMouseWheel(e);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if(dragButton!=MouseButtons.None)return;
        if(e.Button!=MouseButtons.Left && e.Button!=MouseButtons.Right && e.Button!=MouseButtons.Middle)return;
        bool crop=tool==ImageEditTool.Crop;
        if(e.Button==MouseButtons.Left && !crop && !ImageBounds.Contains(e.Location))return;
        if(e.Button==MouseButtons.Left && EdgeCropActive){
            cropEdges=HitCropEdges(e.Location);
            if(cropEdges==CropEdge.None)return;
            cropStart=selection;
            cropMouseStart=e.Location;
            SetCropCursor(cropEdges);
        }
        Focus();
        dragButton=e.Button;
        Capture=true;
        anchor=tip=ImagePoint(e.Location);
        last=e.Location;
        if(dragButton==MouseButtons.Left){
            if(!EdgeCropActive)selection=Rectangle.Empty;
            if(tool==ImageEditTool.Pen)stroke.Add(anchor);
            RefreshView();
        }
    }
    void DragTo(Point p)
    {
        if(dragButton==MouseButtons.Left && EdgeCropActive){
            ResizeCrop(p);
        }else if(dragButton==MouseButtons.Left){
            Point point=ImagePoint(p);
            if(tool==ImageEditTool.Pen && point!=tip)stroke.Add(point);
            tip=point;
            if(tool==ImageEditTool.Crop)selection=DragRectangle();
        }else{
            fitToWindow=false;
            origin.X+=p.X-last.X;
            origin.Y+=p.Y-last.Y;
        }
        last=p; RefreshView();
    }
    CropEdge HitCropEdges(Point p)
    {
        var frame=CropBounds;
        float range=cropGrip+3;
        if(!RectangleF.Inflate(frame,range,range).Contains(p))return CropEdge.None;
        float left=Math.Abs(p.X-frame.Left),right=Math.Abs(p.X-frame.Right);
        float top=Math.Abs(p.Y-frame.Top),bottom=Math.Abs(p.Y-frame.Bottom);
        CropEdge horizontal=Math.Min(left,right)>range?CropEdge.None:left<right?CropEdge.Left:CropEdge.Right;
        CropEdge vertical=Math.Min(top,bottom)>range?CropEdge.None:top<bottom?CropEdge.Top:CropEdge.Bottom;
        return horizontal|vertical;
    }
    void SetCropCursor(CropEdge edges)
    {
        switch(edges){
            case CropEdge.Left:
            case CropEdge.Right: Cursor=Cursors.SizeWE;break;
            case CropEdge.Top:
            case CropEdge.Bottom: Cursor=Cursors.SizeNS;break;
            case CropEdge.Left|CropEdge.Top:
            case CropEdge.Right|CropEdge.Bottom: Cursor=Cursors.SizeNWSE;break;
            case CropEdge.Right|CropEdge.Top:
            case CropEdge.Left|CropEdge.Bottom: Cursor=Cursors.SizeNESW;break;
            default: Cursor=Cursors.Default;break;
        }
    }
    void ResizeCrop(Point point)
    {
        int dx=(int)Math.Round((point.X-cropMouseStart.X)/zoom);
        int dy=(int)Math.Round((point.Y-cropMouseStart.Y)/zoom);
        int left=cropStart.Left,right=cropStart.Right,top=cropStart.Top,bottom=cropStart.Bottom;
        if((cropEdges&CropEdge.Left)!=0)left=Math.Max(0,Math.Min(right-1,left+dx));
        if((cropEdges&CropEdge.Right)!=0)right=Math.Min(Picture.Width,Math.Max(left+1,right+dx));
        if((cropEdges&CropEdge.Top)!=0)top=Math.Max(0,Math.Min(bottom-1,top+dy));
        if((cropEdges&CropEdge.Bottom)!=0)bottom=Math.Min(Picture.Height,Math.Max(top+1,bottom+dy));
        selection=Rectangle.FromLTRB(left,top,right,bottom);
    }
    Rectangle DragRectangle()
    {
        if(anchor.X==tip.X || anchor.Y==tip.Y)return Rectangle.Empty;
        return Rectangle.FromLTRB(Math.Min(anchor.X,tip.X),Math.Min(anchor.Y,tip.Y),Math.Max(anchor.X,tip.X),Math.Max(anchor.Y,tip.Y));
    }
    bool HasMark()
    {
        switch(tool){
            case ImageEditTool.Pen: return stroke.Count>0;
            case ImageEditTool.Rectangle:
            case ImageEditTool.Mosaic: return !DragRectangle().IsEmpty;
            case ImageEditTool.Arrow: return anchor!=tip;
            default: return false;
        }
    }
    void DrawMark(Graphics g)
    {
        if(tool==ImageEditTool.Mosaic){
            Rectangle area=DragRectangle();
            using(var fill=new SolidBrush(Color.FromArgb(78,Skin.Accent)))g.FillRectangle(fill,area);
            using(var edge=new Pen(Skin.Accent,1/zoom){DashStyle=DashStyle.Dash})g.DrawRectangle(edge,area);
            return;
        }
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var pen=new Pen(Color.Red,3){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
            switch(tool){
                case ImageEditTool.Pen:
                    if(stroke.Count==1)g.FillEllipse(Brushes.Red,anchor.X-1.5f,anchor.Y-1.5f,3,3);
                    else g.DrawLines(pen,stroke.ToArray());
                    break;
                case ImageEditTool.Rectangle:
                    g.DrawRectangle(pen,DragRectangle());
                    break;
                case ImageEditTool.Arrow:
                    using(var arrow=new AdjustableArrowCap(4,5)){
                        pen.CustomEndCap=arrow;
                        g.DrawLine(pen,anchor,tip);
                    }
                    break;
            }
        }
    }
    void ApplyMosaic(Graphics destination)
    {
        Rectangle area=DragRectangle();
        const int blockSize=20;
        using(var region=Picture.Clone(area,PixelFormat.Format32bppArgb))
        using(var pixels=new Bitmap(Math.Max(1,area.Width/blockSize),Math.Max(1,area.Height/blockSize))){
            using(var graphics=Graphics.FromImage(pixels))
                ImageTools.Draw(graphics,region,new Rectangle(Point.Empty,pixels.Size));
            destination.CompositingMode=CompositingMode.SourceCopy;
            ImageTools.Draw(destination,pixels,area);
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(dragButton!=MouseButtons.None)DragTo(e.Location);
        else if(EdgeCropActive)SetCropCursor(HitCropEdges(e.Location));
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if(e.Button!=dragButton || dragButton==MouseButtons.None)return;
        DragTo(e.Location);
        if(dragButton==MouseButtons.Left && HasMark()){
            var next=new Bitmap(Picture);
            using(var g=Graphics.FromImage(next)){
                if(tool==ImageEditTool.Mosaic)ApplyMosaic(g);
                else DrawMark(g);
            }
            Replace(next);
        }
        Capture=false;
        if(EdgeCropActive)SetCropCursor(HitCropEdges(e.Location));
        RefreshView();
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if(!Capture){
            dragButton=MouseButtons.None;
            cropEdges=CropEdge.None;
            stroke.Clear();
            Invalidate();
        }
        base.OnMouseCaptureChanged(e);
    }
    static long ImageBytes(Bitmap image){return 4L*image.Width*image.Height;}
    void Replace(Bitmap next)
    {
        history.AddLast(Picture);
        historyBytes+=ImageBytes(Picture);
        Picture=next;
        while(historyBytes>64L*1024*1024 && history.Count>1){
            Bitmap oldest=history.First.Value;
            history.RemoveFirst();
            historyBytes-=ImageBytes(oldest);
            oldest.Dispose();
        }
    }
    internal void Crop()
    {
        if(!CanCrop) return;
        Replace(Picture.Clone(selection,PixelFormat.Format32bppArgb));
        ResetSelection(); Fit();
    }
    internal void Undo()
    {
        if(!CanUndo)return;
        Bitmap previous=history.Last.Value;
        history.RemoveLast();
        historyBytes-=ImageBytes(previous);
        bool resized=Picture.Size!=previous.Size;
        Picture.Dispose();
        Picture=previous;
        ResetSelection();
        if(resized)Fit();else RefreshView();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        ImageTools.Draw(e.Graphics,Picture,ImageBounds);
        if(dragButton==MouseButtons.Left && HasMark()){
            var state=e.Graphics.Save();
            e.Graphics.SetClip(ImageBounds,CombineMode.Intersect);
            e.Graphics.TranslateTransform(origin.X,origin.Y);
            e.Graphics.ScaleTransform(zoom,zoom);
            DrawMark(e.Graphics);
            e.Graphics.Restore(state);
        }
        if(EdgeCropActive)DrawCropFrame(e.Graphics);
        else if(CanCrop) using(var pen=new Pen(Color.Turquoise,2)){
            var frame=CropBounds;
            e.Graphics.DrawRectangle(pen,frame.X,frame.Y,frame.Width,frame.Height);
        }
    }
    void DrawCropFrame(Graphics graphics)
    {
        var frame=CropBounds;
        using(var outside=new Region(ImageBounds))
        using(var shade=new SolidBrush(Color.FromArgb(106,73,73,85))){
            outside.Exclude(frame);
            graphics.FillRegion(shade,outside);
        }
        float middleX=frame.Left+frame.Width/2,middleY=frame.Top+frame.Height/2;
        var grips=new[]{new PointF(frame.Left,frame.Top),new PointF(middleX,frame.Top),new PointF(frame.Right,frame.Top),
            new PointF(frame.Left,middleY),new PointF(frame.Right,middleY),
            new PointF(frame.Left,frame.Bottom),new PointF(middleX,frame.Bottom),new PointF(frame.Right,frame.Bottom)};
        using(var border=new Pen(Skin.Accent,2))
        using(var edge=new Pen(Skin.Accent)){
            graphics.DrawRectangle(border,frame.X,frame.Y,frame.Width,frame.Height);
            foreach(var grip in grips){
                var handle=new RectangleF(grip.X-cropGrip/2f,grip.Y-cropGrip/2f,cropGrip,cropGrip);
                graphics.FillRectangle(Brushes.White,handle);
                graphics.DrawRectangle(edge,handle.X,handle.Y,handle.Width,handle.Height);
            }
        }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){
            Picture.Dispose();
            foreach(var image in history)image.Dispose();
            history.Clear();
        }
        base.Dispose(disposing);
    }
}

internal sealed class ImageEditor : StudioWindow
{
    readonly ImageCanvas canvas;
    internal ImageEditor(Bitmap image)
    {
        Text="截图编辑"; StartPosition=FormStartPosition.CenterScreen; Size=new Size(830,580); MinimumSize=new Size(550,320);
        WindowState=FormWindowState.Normal; MaximizeBox=true;
        canvas=new ImageCanvas(image);
        var bar=new StudioToolbar();
        var crop=bar.Items.Add("裁剪选区",null,delegate {canvas.Crop();});
        var undo=bar.Items.Add("撤销裁剪",null,delegate {canvas.Undo();});
        bar.Items.Add("适应窗口",null,delegate {canvas.Fit();});
        bar.Items.Add("原始大小 100%",null,delegate {canvas.ActualSize();});
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add("复制",null,delegate {Try(delegate {Clipboard.SetImage(canvas.Picture);});});
        bar.Items.Add("保存 PNG",null,delegate {Save();});
        bar.Items.Add("悬浮",null,delegate {new PinnedImage(canvas.Picture,Location).Show();});
        var footer=new StatusStrip {Font=Studio.Small,BackColor=Skin.Paper};
        var info=new ToolStripStatusLabel();
        footer.Items.Add(info); footer.Items.Add(new ToolStripStatusLabel("左键框选裁剪区域  ·  滚轮缩放  ·  右键拖动平移"));
        canvas.Changed+=delegate { info.Text=canvas.Info; crop.Enabled=canvas.CanCrop; undo.Enabled=canvas.CanUndo; };
        Controls.Add(canvas); Controls.Add(bar); Controls.Add(footer);
        Shown+=delegate {canvas.Fit(); canvas.Focus();};
    }
    void Try(Action action){try {action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"截图编辑");}}
    void Save(){Try(delegate {ImageTools.SavePng(this,canvas.Picture);});}
}

internal sealed class PinnedImage : Form
{
    internal event Action<Bitmap> ImageEdited;
    [StructLayout(LayoutKind.Sequential)]
    struct MinMaxInfo { internal Point Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize; }

    [DllImport("user32.dll",SetLastError=true)]
    static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    readonly PopupMenu menu=new PopupMenu();
    Bitmap picture;
    ImageCanvas canvas;
    ToolStrip editBar;
    Rectangle viewingBounds;
    Point grab;
    Point initialLocation;
    float scale;
    bool? roundedFrame;
    internal PinnedImage(Bitmap image,Point location)
    {
        picture=(Bitmap)image.Clone(); Text="悬浮截图"; FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual; AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true; ResizeRedraw=true; TopMost=true; ShowInTaskbar=false;
        Font=Studio.Body;
        BackColor=Skin.Paper;
        KeyPreview=true;
        var area=Screen.FromPoint(location).WorkingArea;
        scale=Math.Min(1f,Math.Min((float)area.Width/image.Width,(float)area.Height/image.Height));
        Bounds=PositionImage(location,ImageSize(scale),area);
        initialLocation=Location;
        menu.AddAction("编辑图片","\uE70F",delegate {BeginEdit();});
        menu.AddAction("复制图片","\uE8C8",delegate {Try(delegate {Clipboard.SetImage(picture);});});
        menu.AddAction("保存 PNG","\uE74E",delegate {Try(delegate {ImageTools.SavePng(this,picture);});});
        menu.Items.Add(new ToolStripSeparator());
        menu.AddAction("关闭悬浮图","\uE711",delegate {Close();}); ContextMenuStrip=menu;
    }
    Size ImageSize(float factor)
    {
        return new Size(Math.Max(1,(int)Math.Round(picture.Width*factor)),Math.Max(1,(int)Math.Round(picture.Height*factor)));
    }
    static Rectangle PositionImage(Point location,Size size,Rectangle area)
    {
        return new Rectangle(new Point(Math.Max(area.Left,Math.Min(area.Right-size.Width,location.X)),
            Math.Max(area.Top,Math.Min(area.Bottom-size.Height,location.Y))),size);
    }
    void BeginEdit()
    {
        if(canvas!=null)return;
        viewingBounds=Bounds;
        ContextMenuStrip=null;
        canvas=new ImageCanvas(picture,true);
        editBar=new StudioToolbar {Dock=DockStyle.Bottom};
        var tools=new[]{
            new ToolStripButton("画笔"){Tag=ImageEditTool.Pen,Checked=true},
            new ToolStripButton("矩形"){Tag=ImageEditTool.Rectangle},
            new ToolStripButton("箭头"){Tag=ImageEditTool.Arrow},
            new ToolStripButton("马赛克"){Tag=ImageEditTool.Mosaic,ToolTipText="拖动框选要打码的区域"},
            new ToolStripButton("裁剪"){Tag=ImageEditTool.Crop,ToolTipText="拖动裁剪框的边缘或角"}
        };
        foreach(var button in tools){
            editBar.Items.Add(button);
            button.Click+=delegate {
                foreach(var item in tools)item.Checked=item==button;
                canvas.SelectTool((ImageEditTool)button.Tag);
            };
        }
        var crop=editBar.Items.Add("应用裁剪",null,delegate {canvas.Crop();});
        var undo=editBar.Items.Add("撤销",null,delegate {canvas.Undo();});
        editBar.Items.Add(new ToolStripSeparator());
        editBar.Items.Add("完成",null,delegate {EndEdit(true);});
        editBar.Items.Add("取消",null,delegate {EndEdit(false);});
        canvas.Changed+=delegate {crop.Enabled=canvas.CanCrop;undo.Enabled=canvas.CanUndo;};
        canvas.SelectTool(ImageEditTool.Pen);

        var work=Screen.FromRectangle(viewingBounds).WorkingArea;
        int inset;
        using(var graphics=CreateGraphics())inset=Studio.Px(8,Studio.Scale(graphics));
        Size barSize=editBar.GetPreferredSize(Size.Empty);
        int availableHeight=Math.Max(1,work.Height-barSize.Height-2*inset);
        int availableWidth=Math.Max(1,work.Width-2*inset);
        float editScale=Math.Min(scale,Math.Min((float)availableWidth/picture.Width,(float)availableHeight/picture.Height));
        Size imageSize=ImageSize(editScale);
        var size=new Size(Math.Min(work.Width,Math.Max(imageSize.Width+2*inset,barSize.Width)),
            Math.Min(work.Height,Math.Max(48,imageSize.Height+2*inset)+barSize.Height));
        SuspendLayout();
        Bounds=PositionImage(new Point(viewingBounds.Left-inset,viewingBounds.Top-inset),size,work);
        Controls.Add(canvas);
        Controls.Add(editBar);
        ResumeLayout(true);
        canvas.SetView(editScale,inset);
        canvas.Focus();
    }
    void EndEdit(bool apply)
    {
        var nextBounds=viewingBounds;
        if(apply){
            var next=(Bitmap)canvas.Picture.Clone();
            bool resized=picture.Size!=next.Size;
            picture.Dispose();
            picture=next;
            if(resized)nextBounds=PositionImage(viewingBounds.Location,ImageSize(scale),Screen.FromRectangle(viewingBounds).WorkingArea);
        }
        SuspendLayout();
        canvas.Dispose();
        editBar.Dispose();
        canvas=null;
        editBar=null;
        ContextMenuStrip=menu;
        Bounds=nextBounds;
        ResumeLayout(true);
        Invalidate();
        if(apply && ImageEdited!=null)ImageEdited(picture);
    }
    void Try(Action action)
    {
        try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key)
    {
        if(key==Keys.Escape){
            if(canvas!=null)EndEdit(false);else Close();
            return true;
        }
        if(canvas!=null && key==Keys.Enter && canvas.Focused && canvas.CanCrop){canvas.Crop();return true;}
        return base.ProcessCmdKey(ref msg,key);
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var size=ImageSize(scale);
        SetWindowPos(Handle,IntPtr.Zero,initialLocation.X,initialLocation.Y,size.Width,size.Height,0x0114);
        Invalidate();
    }
    protected override CreateParams CreateParams
    {
        get{
            var parameters=base.CreateParams;
            parameters.Style|=0x00c00000|0x00040000; // WS_CAPTION | WS_THICKFRAME
            return parameters;
        }
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        roundedFrame=null;
        UpdateFrame();
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateFrame();
    }
    void UpdateFrame()
    {
        if(!IsHandleCreated)return;
        bool rounded=Math.Min(Width,Height)>=20*DeviceDpi/96;
        if(roundedFrame==rounded)return;
        WindowChrome.Apply(Handle,true,rounded);
        roundedFrame=rounded;
    }
    protected override void WndProc(ref Message message)
    {
        // Keep the compositor's frame and use the full window for the image.
        if(message.Msg==0x0083){message.Result=IntPtr.Zero;return;} // WM_NCCALCSIZE
        if(message.Msg==0x0084){message.Result=new IntPtr(1);return;} // HTCLIENT
        // Do not let the hidden native borders impose a larger minimum size.
        if(message.Msg==0x0046){message.Result=IntPtr.Zero;return;} // WM_WINDOWPOSCHANGING
        if(message.Msg==0x0024){ // WM_GETMINMAXINFO
            var sizes=(MinMaxInfo)Marshal.PtrToStructure(message.LParam,typeof(MinMaxInfo));
            sizes.MinTrackSize=new Point(1,1);
            Marshal.StructureToPtr(sizes,message.LParam,false);
            message.Result=IntPtr.Zero;
            return;
        }
        base.WndProc(ref message);
        if(message.Msg==0x02e0)UpdateFrame(); // WM_DPICHANGED
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if(canvas!=null)return;
        Point mouse=PointToScreen(e.Location);
        float next=(float)Math.Min(8,Math.Max(.02,scale*Math.Pow(1.15,e.Delta/120.0)));
        Size size=ImageSize(next);
        int width=size.Width,height=size.Height;
        var bounds=new Rectangle(mouse.X-(int)Math.Round(e.X*(double)width/ClientSize.Width),mouse.Y-(int)Math.Round(e.Y*(double)height/ClientSize.Height),width,height);
        // Move and resize together. SWP_NOCOPYBITS discards the previous client pixels.
        if(SetWindowPos(Handle,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0100|0x0010|0x0004)){
            scale=next; Invalidate(); Update();
        }
    }
    protected override void OnMouseDown(MouseEventArgs e){if(canvas==null && e.Button==MouseButtons.Left){grab=e.Location; Capture=true;}}
    protected override void OnMouseMove(MouseEventArgs e){if(Capture && e.Button==MouseButtons.Left){var p=PointToScreen(e.Location); Location=new Point(p.X-grab.X,p.Y-grab.Y);}}
    protected override void OnMouseUp(MouseEventArgs e){Capture=false; base.OnMouseUp(e);}
    protected override void OnPaint(PaintEventArgs e)
    {
        if(canvas!=null)return;
        e.Graphics.Clear(BackColor);
        ImageTools.Draw(e.Graphics,picture,ClientRectangle);
    }
    protected override void Dispose(bool disposing){if(disposing){picture.Dispose();menu.Dispose();}base.Dispose(disposing);}
}
