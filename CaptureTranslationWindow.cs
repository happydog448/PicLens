using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class CaptureTranslationWindow : StudioWindow
{
    readonly Bitmap screenshot;
    readonly Rectangle captureBounds;
    readonly ComboBox sourceLanguage=new LanguageBox(),targetLanguage=new LanguageBox();
    readonly Button compare=Skin.Button("对照",false), pin=Skin.Button("钉在桌面",false),
        extract=Skin.Button("提取文字",true), retranslate=Skin.Button("重新翻译",false),
        copy=Skin.Button("复制结果",false), close=Skin.Button("关闭",false);
    readonly PlainEditor original=TextArea("识别文字"),result=TextArea("译文");
    readonly Label resultTitle=PaneTitle("译文");
    readonly Label status=new Label {AutoSize=true,ForeColor=Skin.Muted};
    readonly TableLayoutPanel texts=new TableLayoutPanel {ColumnCount=2,RowCount=1,Dock=DockStyle.Fill,Margin=Padding.Empty};
    readonly TableLayoutPanel originalPane,resultPane;
    CancellationTokenSource pending;
    int detected=-1;
    bool comparing,extracting,translationStarted,corrected;
    string recognizedStatus="正在本地识别…",translatedText="",translationStatus="";
    internal event Action<string,string> ResultChanged;

    internal CaptureTranslationWindow(Bitmap image,Rectangle bounds,int target)
    {
        screenshot=(Bitmap)image.Clone();
        captureBounds=bounds;
        Text="截图翻译 · PicLens";
        Icon=Icon.ExtractAssociatedIcon(typeof(CaptureTranslationWindow).Assembly.Location);
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        ForeColor=Skin.Ink;BackColor=Skin.Paper;
        var layout=new TableLayoutPanel {ColumnCount=1,RowCount=4,Dock=DockStyle.Fill};
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,59));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,41));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var preview=new PictureBox {Image=screenshot,SizeMode=PictureBoxSizeMode.Zoom,Dock=DockStyle.Fill,BackColor=Skin.Paper};
        layout.Controls.Add(preview,0,0);

        var toolbar=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,BackColor=Color.White,Padding=new Padding(4)};
        layout.Controls.Add(toolbar,0,1);
        sourceLanguage.AccessibleName="检测语言和原文语言";
        targetLanguage.AccessibleName="目标语言";
        sourceLanguage.Items.Add("自动检测");
        Choose(sourceLanguage,0);Choose(targetLanguage,target);
        var arrow=new Label {Text="→",AutoSize=true,Anchor=AnchorStyles.None,ForeColor=Skin.Accent};
        toolbar.Controls.AddRange(new Control[]{sourceLanguage,arrow,targetLanguage,compare,extract,retranslate,copy,pin,close});
        compare.Click+=delegate { comparing=!comparing;UpdateComparison(); };
        pin.Click+=delegate { TopMost=!TopMost;pin.Text=TopMost?"取消固定":"钉在桌面"; };
        extract.Click+=async delegate {
            SetExtraction(!extracting);
            if(!extracting && !translationStarted && !corrected)await UpdateTranslation();
        };
        retranslate.Click+=async delegate {await UpdateTranslation();};
        copy.Click+=delegate {
            string text=extracting?original.Text:result.Text;
            if(text.Length==0)return;
            try{Clipboard.SetText(text);status.Text=extracting?"原文已复制。":"译文已复制。";}
            catch(System.Runtime.InteropServices.ExternalException){status.Text="剪贴板暂时不可用，请重试。";}
        };
        close.Click+=delegate {Close();};
        sourceLanguage.SelectedIndexChanged+=LanguageChanged;
        targetLanguage.SelectedIndexChanged+=LanguageChanged;

        texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,0));
        texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        originalPane=TextPane(PaneTitle("识别文字"),original);
        texts.Controls.Add(originalPane,0,0);
        resultPane=TextPane(resultTitle,result);
        texts.Controls.Add(resultPane,1,0);
        original.TextChanged+=delegate {if(!original.ReadOnly)OriginalEdited();};
        layout.Controls.Add(texts,0,2);
        status.Margin=new Padding(6,6,4,3);
        layout.Controls.Add(status,0,3);
        SetExtraction(false);

        KeyPreview=true;
        KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape){e.Handled=true;Close();}};
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        using(var graphics=CreateGraphics()){
            float scale=graphics.DpiX/96f;
            Padding=new Padding((int)(8*scale));
            sourceLanguage.Width=(int)(170*scale);
            targetLanguage.Width=(int)(106*scale);
            var work=Screen.FromRectangle(captureBounds).WorkingArea;
            ClientSize=new Size(Math.Min(work.Width-28,Math.Min((int)(1120*scale),Math.Max((int)(750*scale),screenshot.Width))),
                Math.Min(work.Height-64,Math.Min((int)(860*scale),Math.Max((int)(380*scale),screenshot.Height+(int)(222*scale)))));
            MinimumSize=new Size(Math.Min(Width,(int)(500*scale)),Math.Min(Height,(int)(320*scale)));
            Location=new Point(Math.Max(work.Left,Math.Min(captureBounds.Left,work.Right-Width)),
                Math.Max(work.Top,Math.Min(captureBounds.Top,work.Bottom-Height)));
        }
    }

    internal async void ReadText(Func<Bitmap,Task<string>> recognize)
    {
        try{
            string text=await recognize(screenshot);
            if(IsDisposed)return;
            if(text.Length==0){recognizedStatus="未识别到文字，可在原文区手动输入。";ShowResult();return;}
            DetectLanguage(text);
            original.Text=text;
            original.ReadOnly=false;
            if(ResultChanged!=null)ResultChanged(text,"");
            if(extracting)ShowResult();
            else await UpdateTranslation();
        }catch(Exception ex){
            if(!IsDisposed){recognizedStatus="文字识别失败。"+ex.Message;ShowResult();}
        }finally{if(!IsDisposed)original.ReadOnly=false;}
    }

    void DetectLanguage(string text)
    {
        detected=TextTranslation.Detect(text);
        string label=detected>=0?"检测到"+TextTranslation.Languages[detected]:"未检测到语言";
        if(sourceLanguage.Items[0].ToString()!=label){
            sourceLanguage.SelectedIndexChanged-=LanguageChanged;
            sourceLanguage.Items[0]=label;
            if(sourceLanguage.SelectedIndex<0)sourceLanguage.SelectedIndex=0;
            sourceLanguage.SelectedIndexChanged+=LanguageChanged;
        }
    }
    async void LanguageChanged(object sender,EventArgs e){await UpdateTranslation();}

    void OriginalEdited()
    {
        corrected=true;
        if(pending!=null)pending.Cancel();
        translatedText="";
        translationStatus="原文已修改，可点「重新翻译」。";
        if(ResultChanged!=null)ResultChanged(original.Text,"");
        ShowResult();
    }

    async Task UpdateTranslation()
    {
        if(IsDisposed || extracting || original.TextLength==0)return;
        translationStarted=true;
        if(pending!=null)pending.Cancel();
        translatedText="";
        DetectLanguage(original.Text);
        int from=sourceLanguage.SelectedIndex<=0?detected:sourceLanguage.SelectedIndex-1;
        if(from<0){
            translationStatus="请选择原文语言后翻译。";
            ShowResult();
            return;
        }

        var request=new CancellationTokenSource();
        pending=request;
        string input=original.Text;
        int target=targetLanguage.SelectedIndex;
        translationStatus="正在翻译…";
        ShowResult();
        try{
            string translation=await TextTranslation.TranslateAsync(input,from,target,request.Token);
            if(!IsDisposed && pending==request && !request.IsCancellationRequested){
                translatedText=translation;
                translationStatus=from==target?"原文和目标语言相同。":"翻译完成。";
                ShowResult();
                if(ResultChanged!=null)ResultChanged(input,translation);
            }
        }catch(Exception ex){
            if(!IsDisposed && pending==request && !request.IsCancellationRequested){
                translationStatus="翻译失败。"+ex.Message;
                ShowResult();
            }
        }finally{
            if(pending==request)pending=null;
            request.Dispose();
        }
    }

    void SetExtraction(bool value)
    {
        if(extracting!=value){
            originalPane.SuspendLayout();resultPane.SuspendLayout();
            original.Parent.Controls.Remove(original);
            result.Parent.Controls.Remove(result);
            (value?resultPane:originalPane).Controls.Add(original,0,1);
            (value?originalPane:resultPane).Controls.Add(result,0,1);
            originalPane.ResumeLayout(true);resultPane.ResumeLayout(true);
        }
        extracting=value;
        extract.Text=value?"显示译文":"提取文字";
        resultTitle.Text=value?"识别文字":"译文";
        copy.Text=value?"复制原文":"复制译文";
        sourceLanguage.Enabled=targetLanguage.Enabled=compare.Enabled=!value;
        UpdateComparison();
        ShowResult();
    }

    void ShowResult()
    {
        if(result.Text!=translatedText)result.Text=translatedText;
        copy.Enabled=(extracting?original.TextLength:result.TextLength)>0;
        retranslate.Enabled=!extracting && original.TextLength>0;
        status.Text=original.TextLength==0?(corrected?"可在原文区输入文字。":recognizedStatus):
            extracting?"原文可直接修改，改好后可复制。":translationStatus;
    }

    void UpdateComparison()
    {
        bool value=comparing && !extracting;
        originalPane.Visible=value;
        texts.ColumnStyles[0].Width=value?50:0;
        texts.ColumnStyles[1].Width=value?50:100;
        compare.BackColor=value?Skin.Accent:Color.White;
        compare.ForeColor=value?Color.White:Skin.Ink;
        compare.AccessibleDescription=value?"原文对照已开启":"原文对照已关闭";
    }

    static void Choose(ComboBox box,int selected)
    {
        box.DropDownStyle=ComboBoxStyle.DropDownList;
        box.Items.AddRange(TextTranslation.Languages);
        box.SelectedIndex=selected;
    }

    static PlainEditor TextArea(string name)
    {
        return new PlainEditor {AccessibleName=name,Dock=DockStyle.Fill,ReadOnly=true};
    }

    static Label PaneTitle(string title)
    {
        return new Label {Text=title,Font=Studio.Strong,ForeColor=Skin.Ink,AutoSize=true,Margin=new Padding(0,0,0,5)};
    }

    static TableLayoutPanel TextPane(Label title,PlainEditor text)
    {
        var pane=new TableLayoutPanel {ColumnCount=1,RowCount=2,Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(9),Margin=new Padding(3,5,3,0)};
        pane.RowStyles.Add(new RowStyle(SizeType.AutoSize));pane.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        pane.Controls.Add(title,0,0);
        pane.Controls.Add(text,0,1);
        return pane;
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){
            if(pending!=null)pending.Cancel();
            screenshot.Dispose();
        }
        base.Dispose(disposing);
    }
}
