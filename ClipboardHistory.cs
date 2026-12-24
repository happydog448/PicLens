using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal enum ClipKind { Text, Image, Files }

internal sealed class ClipItem : IDisposable
{
    internal string Text;
    internal Bitmap Image;
    internal string[] Files;
    internal bool Pinned;
    internal readonly DateTime Time=DateTime.Now;
    internal ClipKind Kind {get {return Files!=null?ClipKind.Files:Image!=null?ClipKind.Image:ClipKind.Text;}}
    internal long Bytes
    {
        get {
            if(Files!=null)return Files.Sum(path=>2L*path.Length);
            return Image==null?2L*Text.Length:4L*Image.Width*Image.Height;
        }
    }
    internal string Details {get {return Files!=null?string.Join(Environment.NewLine,Files):Text;}}
    internal string SizeLabel {get {return Files!=null?Files.Length+" 个文件":Image!=null?Image.Width+" × "+Image.Height:Text.Length+" 字符";}}
    public override string ToString()
    {
        return Files!=null?Files[0]:Image!=null?"图像 "+SizeLabel:Text;
    }
    public void Dispose(){if(Image!=null) Image.Dispose();}
}

internal sealed class ClipboardHistory : IDisposable
{
    [DllImport("user32.dll")] internal static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    const long Budget=64L*1024*1024;
    internal readonly List<ClipItem> Items=new List<ClipItem>();
    internal bool WindowTopMost;
    internal event Action Changed;
    readonly Timer retry=new Timer {Interval=90};
    int attempts;
    uint handled;
    internal ClipboardHistory(){retry.Tick+=delegate {Read();};}
    internal void Notify(){attempts=0; retry.Stop(); Read();}
    void Read()
    {
        retry.Stop();
        uint seq=GetClipboardSequenceNumber();
        if(seq==handled) return;
        try {
            var data=Clipboard.GetDataObject();
            if(data==null) return;
            if(data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")){handled=seq;return;}
            if(data.GetDataPresent("CanIncludeInClipboardHistory")){
                var flag=data.GetData("CanIncludeInClipboardHistory") as System.IO.MemoryStream;
                if(flag!=null && Array.IndexOf(flag.ToArray(),(byte)1)<0){handled=seq;return;}
            }
            ClipItem item=ReadItem(data);
            handled=seq; if(item!=null) Insert(item);
        } catch(ExternalException){if(++attempts<6) retry.Start();}
        catch(System.Threading.ThreadStateException){ }
        catch(ArgumentException){ }
    }
    static ClipItem ReadItem(IDataObject data)
    {
        if(data.GetDataPresent(DataFormats.FileDrop)){
            var paths=data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null){
                var files=Array.FindAll(paths,path=>!string.IsNullOrEmpty(path));
                if(files.Length>0)return new ClipItem {Files=files};
            }
        }
        if(data.GetDataPresent(DataFormats.Bitmap)){
            using(var image=data.GetData(DataFormats.Bitmap) as Image){
                if(image!=null && 4L*image.Width*image.Height<=Budget)return new ClipItem {Image=new Bitmap(image)};
            }
        }
        if(!data.GetDataPresent(DataFormats.UnicodeText))return null;
        var text=data.GetData(DataFormats.UnicodeText) as string;
        return string.IsNullOrEmpty(text)?null:new ClipItem {Text=text};
    }
    internal void Insert(ClipItem item)
    {
        var latest=Items.Count==0?null:Items[0];
        if(item.Bytes>Budget || (latest!=null && ((item.Text!=null && item.Text==latest.Text) ||
            (item.Files!=null && latest.Files!=null && item.Files.SequenceEqual(latest.Files,StringComparer.OrdinalIgnoreCase))))){
            item.Dispose();
            return;
        }
        Items.Insert(0,item);
        long bytes=Items.Sum(row=>row.Bytes);
        while(Items.Count>30 || bytes>Budget){
            int index=Items.FindLastIndex(row=>!row.Pinned);
            var discarded=Items[index];
            bytes-=discarded.Bytes;
            Items.RemoveAt(index);
            discarded.Dispose();
        }
        if(Changed!=null) Changed();
    }
    internal void TogglePin(ClipItem item)
    {
        item.Pinned=!item.Pinned;
        if(Changed!=null)Changed();
    }
    internal void Remove(ClipItem item)
    {
        if(!Items.Remove(item))return;
        if(Changed!=null)Changed();
        item.Dispose();
    }
    internal void Restore(ClipItem item)
    {
        if(item.Files!=null){
            var paths=new StringCollection();
            paths.AddRange(item.Files);
            var data=new DataObject();
            data.SetFileDropList(paths);
            using(var effect=new MemoryStream(BitConverter.GetBytes(1))){
                data.SetData("Preferred DropEffect",false,effect);
                Clipboard.SetDataObject(data,true,6,80);
            }
        }else if(item.Image!=null) Clipboard.SetImage(item.Image); else Clipboard.SetText(item.Text);
        handled=GetClipboardSequenceNumber();
    }
    internal void Clear()
    {
        foreach(var item in Items) item.Dispose(); Items.Clear(); if(Changed!=null) Changed();
    }
    public void Dispose(){retry.Dispose(); Clear();}
}

internal sealed class HistoryWindow : StudioWindow
{
    readonly ClipboardHistory history;
    readonly ListBox list=new ListBox {Dock=DockStyle.Fill,IntegralHeight=false,BorderStyle=BorderStyle.None,
        DrawMode=DrawMode.OwnerDrawVariable,AccessibleName="剪贴板记录"};
    readonly TextBox search=new TextBox {Dock=DockStyle.Fill,BorderStyle=BorderStyle.FixedSingle,Font=Studio.Body,AccessibleName="搜索剪贴板"};
    readonly PlainEditor text=new PlainEditor {Dock=DockStyle.Fill,ReadOnly=true};
    readonly PictureBox preview=new PictureBox {Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Skin.Paper};
    readonly StudioButton restore=new StudioButton("复制",ButtonLook.Primary){Symbol="\uE8C8"},
        edit=new StudioButton("编辑图片",ButtonLook.Outline),pin=new StudioButton("置顶记录",ButtonLook.Outline),
        remove=new StudioButton("删除记录",ButtonLook.Outline),stay=new StudioButton("窗口置顶",ButtonLook.Outline),
        clear=new StudioButton("清空历史",ButtonLook.Quiet);
    readonly StudioButton[] categories={
        new StudioButton("全部",ButtonLook.Selected),new StudioButton("文本",ButtonLook.Quiet),
        new StudioButton("图像",ButtonLook.Quiet),new StudioButton("文件",ButtonLook.Quiet),
        new StudioButton("已置顶",ButtonLook.Quiet)
    };
    readonly Label empty=Studio.Label("还没有剪贴板记录",Studio.Body,Skin.Muted),
        count=new Label {Font=Studio.Small,ForeColor=Skin.Muted,TextAlign=ContentAlignment.MiddleLeft};
    readonly TableLayoutPanel layout=new TableLayoutPanel {ColumnCount=1,RowCount=4,Dock=DockStyle.Fill};
    readonly TableLayoutPanel header=new TableLayoutPanel {ColumnCount=3,Dock=DockStyle.Fill};
    readonly TableLayoutPanel body=new TableLayoutPanel {ColumnCount=2,RowCount=1,Dock=DockStyle.Fill};
    readonly TableLayoutPanel sidebar=new TableLayoutPanel {ColumnCount=2,RowCount=4,Dock=DockStyle.Fill};
    int filter;
    bool loading;

    internal HistoryWindow(ClipboardHistory model)
    {
        history=model;Text="剪贴板 · PicLens";StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
        TopMost=model.WindowTopMost;UpdateTopmost();
        foreach(var b in new[]{restore,edit,pin,remove,stay,clear})b.Dock=DockStyle.Fill;
        empty.Dock=DockStyle.Fill;empty.TextAlign=ContentAlignment.MiddleCenter;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute));
        Controls.Add(layout);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
        header.Controls.Add(Studio.Label("搜索",Studio.Strong,Skin.Ink),0,0);
        header.Controls[0].Dock=DockStyle.Fill;
        header.Controls.Add(search,1,0);
        header.Controls.Add(stay,2,0);
        layout.Controls.Add(header,0,0);
        var tabs=new TableLayoutPanel {ColumnCount=categories.Length,RowCount=1,Dock=DockStyle.Fill};
        for(int i=0;i<categories.Length;i++){
            int index=i;
            tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,20));
            categories[i].Dock=DockStyle.Fill;
            categories[i].Click+=delegate {SelectFilter(index);};
            tabs.Controls.Add(categories[i],i,0);
        }
        layout.Controls.Add(tabs,0,1);

        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
        var records=new Panel {Dock=DockStyle.Fill,BackColor=Color.White};
        records.Controls.Add(list);records.Controls.Add(empty);
        body.Controls.Add(records,0,0);
        body.Controls.Add(sidebar,1,0);
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        for(int i=0;i<2;i++)sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute));
        sidebar.Controls.Add(restore,0,0);sidebar.Controls.Add(edit,1,0);
        sidebar.Controls.Add(pin,0,1);sidebar.Controls.Add(remove,1,1);
        var detail=new Panel {Dock=DockStyle.Fill,Padding=new Padding(8),BackColor=Color.White};
        detail.Controls.Add(text);detail.Controls.Add(preview);
        sidebar.Controls.Add(detail,0,2);sidebar.SetColumnSpan(detail,2);
        sidebar.Controls.Add(clear,0,3);sidebar.SetColumnSpan(clear,2);
        layout.Controls.Add(body,0,2);
        count.Dock=DockStyle.Fill;layout.Controls.Add(count,0,3);

        restore.Click+=delegate {CopySelected();};
        edit.Click+=delegate {var item=Selected;if(item!=null && item.Image!=null)new ImageEditor(item.Image).Show();};
        pin.Click+=delegate {
            var item=Selected;
            if(item==null)return;
            history.TogglePin(item);
            if(item.Pinned && list.Items.Count>0)list.TopIndex=0;
        };
        remove.Click+=delegate {var item=Selected;if(item!=null)history.Remove(item);};
        stay.Click+=delegate {TopMost=!TopMost;history.WindowTopMost=TopMost;UpdateTopmost();};
        clear.Click+=delegate {
            if(history.Items.Count>0 && MessageBox.Show(this,"清空本次运行的全部剪贴板记录？",Text,
                MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK)history.Clear();
        };
        list.DoubleClick+=delegate {CopySelected();};
        list.KeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.KeyCode==Keys.Enter){CopySelected();e.SuppressKeyPress=true;}
            if(e.KeyCode==Keys.Delete && Selected!=null){history.Remove(Selected);e.SuppressKeyPress=true;}
        };
        list.SelectedIndexChanged+=delegate {if(!loading)ShowSelected();};
        list.MeasureItem+=MeasureCard;
        list.DrawItem+=PaintCard;
        search.TextChanged+=delegate {Reload();};
        history.Changed+=Reload;
    }

    protected override void OnLoad(EventArgs e)
    {
        var work=Screen.FromPoint(Cursor.Position).WorkingArea;
        using(var g=CreateGraphics()){
            float scale=Studio.Scale(g);
            layout.Padding=new Padding(Studio.Px(12,scale));
            layout.RowStyles[0].Height=Studio.Px(43,scale);
            layout.RowStyles[1].Height=Studio.Px(40,scale);
            layout.RowStyles[3].Height=Studio.Px(26,scale);
            header.ColumnStyles[0].Width=Studio.Px(53,scale);
            header.ColumnStyles[2].Width=Studio.Px(104,scale);
            search.Margin=new Padding(3,Studio.Px(7,scale),Studio.Px(9,scale),3);
            body.ColumnStyles[1].Width=Studio.Px(224,scale);
            sidebar.RowStyles[0].Height=sidebar.RowStyles[1].Height=sidebar.RowStyles[3].Height=Studio.Px(37,scale);
            MinimumSize=new Size(Math.Min(work.Width,Studio.Px(570,scale)),Math.Min(work.Height,Studio.Px(340,scale)));
        }
        Size=new Size(Math.Min(1480,work.Width-16),Math.Min(840,work.Height-16));
        Location=new Point(work.Left+(work.Width-Width)/2,work.Top+(work.Height-Height)/2);
        base.OnLoad(e);
        Reload();
    }
    ClipItem Selected {get {return list.SelectedItem as ClipItem;}}
    void UpdateTopmost()
    {
        stay.Text=TopMost?"取消窗口置顶":"窗口置顶";
        stay.Look=TopMost?ButtonLook.Selected:ButtonLook.Outline;
        stay.Invalidate();
    }
    void SelectFilter(int index)
    {
        filter=index;
        for(int i=0;i<categories.Length;i++){
            categories[i].Look=i==index?ButtonLook.Selected:ButtonLook.Quiet;
            categories[i].Invalidate();
        }
        Reload();
    }
    bool Matches(ClipItem item,string query)
    {
        if(filter==4 && !item.Pinned)return false;
        if(filter>=1 && filter<=3 && (int)item.Kind!=filter-1)return false;
        if(query.Length==0)return true;
        if(item.Files!=null)return Array.Exists(item.Files,path=>path.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0);
        return (item.Text??("图像 "+item.SizeLabel)).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
    }
    void Reload()
    {
        var selected=Selected;
        var first=list.TopIndex>0 && list.TopIndex<list.Items.Count?list.Items[list.TopIndex]:null;
        string query=search.Text.Trim();
        loading=true;
        list.BeginUpdate();
        try{
            list.Items.Clear();
            foreach(var item in history.Items.Where(row=>Matches(row,query)).OrderByDescending(row=>row.Pinned))
                list.Items.Add(item);
            if(list.Items.Count>0){
                int index=selected==null?-1:list.Items.IndexOf(selected);
                list.SelectedIndex=Math.Max(0,index);
                index=first==null?-1:list.Items.IndexOf(first);
                if(index>=0)list.TopIndex=index;
            }
        }finally{loading=false;list.EndUpdate();}
        empty.Text=history.Items.Count==0?"还没有剪贴板记录":"没有符合条件的记录";
        empty.Visible=list.Items.Count==0;
        count.Text=list.Items.Count+" 条记录 · 双击复制";
        clear.Enabled=history.Items.Count>0;
        ShowSelected();
    }
    void ShowSelected()
    {
        var row=Selected;
        restore.Enabled=pin.Enabled=remove.Enabled=row!=null;
        pin.Text=row!=null && row.Pinned?"取消置顶":"置顶记录";
        bool hasImage=row!=null && row.Image!=null;
        edit.Enabled=preview.Visible=hasImage;
        preview.Image=hasImage?row.Image:null;
        text.Visible=!hasImage;
        text.Text=row==null?"":row.Details??"";
    }
    void CopySelected()
    {
        var row=Selected;
        if(row==null)return;
        try{
            history.Restore(row);
            if(TopMost)count.Text="已复制 · "+row.SizeLabel;
            else Close();
        }catch(ExternalException){count.Text="剪贴板暂时不可用，请重试。";}
    }

    void MeasureCard(object sender,MeasureItemEventArgs e)
    {
        var item=e.Index>=0 && e.Index<list.Items.Count?list.Items[e.Index] as ClipItem:null;
        e.ItemHeight=Studio.Px(item!=null && item.Image!=null?158:100,Studio.Scale(e.Graphics));
    }
    void PaintCard(object sender,DrawItemEventArgs e)
    {
        if(e.Index<0 || e.Index>=list.Items.Count)return;
        var row=(ClipItem)list.Items[e.Index];
        var g=e.Graphics;
        float scale=Studio.Scale(g);
        Func<int,int> px=n=>Studio.Px(n,scale);
        bool selected=(e.State&DrawItemState.Selected)!=0;
        using(var paper=new SolidBrush(Color.White))g.FillRectangle(paper,e.Bounds);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var card=Rectangle.Inflate(e.Bounds,-px(5),-px(3));
        Studio.Tile(g,card,9*scale,selected?Skin.Paper:Color.White,selected?Skin.Accent:Skin.Line);
        var content=Rectangle.FromLTRB(card.Left+px(12),card.Top+px(8),card.Right-px(12),card.Bottom-px(27));
        if(row.Image!=null && content.Width>0 && content.Height>0){
            float ratio=Math.Min(1.25f,Math.Min((float)content.Width/row.Image.Width,(float)content.Height/row.Image.Height));
            var w=Math.Max(1,Studio.Px(row.Image.Width,ratio));var h=Math.Max(1,Studio.Px(row.Image.Height,ratio));
            ImageTools.Draw(g,row.Image,new Rectangle(content.Left+(content.Width-w)/2,content.Top+(content.Height-h)/2,w,h));
        }else{
            string summary=row.Files==null?row.Text:string.Join(Environment.NewLine,row.Files.Take(3).Select(FileName));
            if(summary!=null){
                summary=summary.Substring(0,Math.Min(500,summary.Length));
                TextRenderer.DrawText(g,summary,Studio.Body,content,Skin.Ink,
                    TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl);
            }
        }
        var metadata=new Rectangle(content.Left,card.Bottom-px(25),content.Width,px(22));
        const TextFormatFlags metaFlags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g,(row.Pinned?"已置顶  ·  ":"")+row.Time.ToString("HH:mm"),Studio.Small,metadata,Skin.Muted,metaFlags);
        TextRenderer.DrawText(g,row.SizeLabel,Studio.Small,metadata,Skin.Muted,metaFlags|TextFormatFlags.Right);
        if(selected && list.Focused)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(card,-px(3),-px(3)));
    }
    static string FileName(string path)
    {
        try{string name=Path.GetFileName(path.TrimEnd('\\','/'));return name.Length>0?name:path;}
        catch(ArgumentException){return path;}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){history.Changed-=Reload;preview.Image=null;}
        base.Dispose(disposing);
    }
}
