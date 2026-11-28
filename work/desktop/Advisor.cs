using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using System.Windows.Forms;

[assembly: AssemblyTitle("Melvor Pilot")]
[assembly: AssemblyProduct("Melvor Pilot")]
[assembly: AssemblyDescription("Skilling automation for Melvor Idle 2")]
[assembly: AssemblyCompany("Melvor Pilot")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyFileVersion("1.0.1.0")]

internal sealed class Recipe {
    internal string Skill,Name; internal int Level; internal double Xp,Seconds;
    internal Dictionary<string,int> Cost;
    internal static readonly Recipe[] All=Load();
    static Recipe[] Load(){
        var list=new List<Recipe>();
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.tsv"))){
            string line;while((line=r.ReadLine())!=null){
                if(line.Length==0) continue;
                string[] v=line.Split('\t');
                var parts=v[5].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(c=>c.Split('='));
                list.Add(new Recipe{Skill=v[0],Level=int.Parse(v[1]),Name=v[2],Xp=double.Parse(v[3],CultureInfo.InvariantCulture),Seconds=double.Parse(v[4],CultureInfo.InvariantCulture),Cost=parts.ToDictionary(p=>p[0],p=>int.Parse(p[1]))});
            }
        }
        return list.ToArray();
    }
}
internal static class Planner{
    static readonly int[] Threshold=Thresholds();
    static int[] Thresholds(){var t=new int[100];int sum=0;for(int i=1;i<99;i++){sum+=(int)Math.Floor(i+300*Math.Pow(2,i/7d));t[i+1]=sum/4;}return t;}
    internal static int Level(double xp){int n=1;while(n<99&&Threshold[n+1]<=xp)n++;return n;}
    internal static string Pretty(string id){return System.Text.RegularExpressions.Regex.Replace(id,"(?<=[a-z0-9])(?=[A-Z])"," ");}
    sealed class Option{internal Recipe Train,Goal;internal int Runs;internal double Time;internal bool Ready;}
    internal static string Advice(Snapshot s,string focus){
        var options=new List<Option>();var missing=new List<string>();var prerequisites=new List<string>();
        foreach(var group in Recipe.All.GroupBy(r=>r.Skill)){
            if(focus!="All skills" && focus!=group.Key)continue;
            var requirement=s.MissingUnlock(group.Key);
            if(requirement!=null){prerequisites.Add(group.Key+": "+requirement);continue;}
            double xp;if(!s.XP.TryGetValue(group.Key,out xp))continue;
            int lv=Level(xp);
            var future=group.Where(r=>r.Level>lv && r.Level<Threshold.Length).OrderBy(r=>r.Level).ToList();
            if(future.Count==0)continue;
            int target=future[0].Level;
            var targets=future.TakeWhile(r=>r.Level==target).ToArray();
            var plans=new List<Option>();
            foreach(var train in group.Where(r=>r.Level<=lv && r.Xp>0 && r.Seconds>0)){
                int runs=(int)Math.Ceiling((Threshold[target]-xp)/train.Xp);
                if(runs<1 || train.Cost.Any(c=>Stock(s,c.Key)<(long)runs*c.Value))continue;
                var ready=targets.FirstOrDefault(t=>t.Cost.All(c=>{
                    int spent;train.Cost.TryGetValue(c.Key,out spent);
                    return Stock(s,c.Key)-(long)runs*spent>=c.Value;
                }));
                plans.Add(new Option{Train=train,Goal=ready??targets[0],Runs=runs,Time=runs*train.Seconds,Ready=ready!=null});
            }
            if(plans.Count>0)options.Add(plans.OrderByDescending(p=>p.Ready).ThenBy(p=>p.Time).First());
            else{
                var choices=group.Where(r=>r.Level<=lv && r.Xp>0 && r.Cost.Count>0).Select(r=>{
                    long n=(long)Math.Ceiling((Threshold[target]-xp)/r.Xp);
                    var deficits=r.Cost.Select(c=>new {Item=c.Key,Quantity=Math.Max(0L,n*c.Value-Stock(s,c.Key))}).Where(c=>c.Quantity>0).ToArray();
                    return new {Recipe=r,Runs=n,Deficits=deficits, Coverage=r.Cost.Min(c=>Math.Min(1d,Stock(s,c.Key)/(double)(n*c.Value)))};
                }).OrderByDescending(a=>a.Coverage).ThenBy(a=>a.Deficits.Length).ThenBy(a=>a.Runs*a.Recipe.Seconds).FirstOrDefault();
                if(choices!=null)missing.Add(String.Format("{0} {1}: {2:N0} x {3}. Still needed: {4}.",group.Key,target,choices.Runs,choices.Recipe.Name,String.Join(", ",choices.Deficits.Select(c=>c.Quantity.ToString("N0")+" "+Pretty(c.Item)))));
            }
        }
        var b=new StringBuilder();
        b.AppendLine("STOCKED ROUTES TO YOUR NEXT RECIPE UNLOCK").AppendLine();
        int rank=0;
        foreach(var p in options.OrderByDescending(p=>p.Ready).ThenBy(p=>p.Time).Take(5)){
            b.AppendFormat("{0}. {1} {2}  |  {3}\r\n",++rank,p.Train.Skill,p.Goal.Level,p.Goal.Name);
            b.AppendFormat("    Do {0:N0} x {1}  |  approx. {2}\r\n",p.Runs,p.Train.Name,Duration(p.Time));
            if(p.Train.Cost.Count>0)b.Append("    Uses ").AppendLine(String.Join(", ",p.Train.Cost.Select(c=>((long)c.Value*p.Runs).ToString("N0")+" "+Pretty(c.Key))));
            b.AppendLine(p.Ready?"    Enough inputs remain for the unlocked recipe.":"    Further inputs may be needed for the unlocked recipe.").AppendLine();
        }
        if(rank==0 && (focus=="All skills" || !SkillMilestones.Skills.Contains(focus)))b.AppendLine("No single stocked recipe reaches the next modeled unlock.").AppendLine();
        if(missing.Count>0){b.AppendLine("ROUTES THAT NEED MORE MATERIALS");foreach(string line in missing.Take(6))b.AppendLine(line);b.AppendLine();}
        if(prerequisites.Count>0){b.AppendLine("LOCKED SKILLS");foreach(var text in prerequisites)b.AppendLine(text);b.AppendLine();}
        SkillMilestones.Append(b,s,focus);
        b.Append("Save estimates use base XP and intervals. Routes each use one recipe and your unlocked bank stacks. Ranking favors an unlock you can immediately use, then the shortest training time. Quests, gathering, trade-offs between competing goals, and material resale are outside this estimate.");
        return b.ToString();
    }
    static long Stock(Snapshot s,string item){long n;return !s.Locked.Contains(item)&&s.Items.TryGetValue(item,out n)?n:0;}
    static string Duration(double seconds){return seconds<60?seconds.ToString("0")+" sec":seconds<3600?(seconds/60).ToString("0.#")+" min":(seconds/3600).ToString("0.#")+" hr";}
}
internal sealed class ActivityRune : Control {
    internal const int SizePx=124;
    string state="";
    readonly Stopwatch clock=Stopwatch.StartNew();
    internal bool MotionEnabled = true;
    internal bool IsAnimating { get { return MotionEnabled && (state=="Running" || state=="Restocking"); } }
    internal ActivityRune(){
        Size=new Size(SizePx,SizePx);
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
            ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent;
        TabStop=false;
    }
    internal void SetState(string value){if(state!=value){state=value;Invalidate();}}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float x=Width/2f,y=Height/2f;
        bool moving=IsAnimating;
        Color glow=state=="Restocking" ? Color.FromArgb(253,188,117) :
            state=="Running" ? Color.FromArgb(115,249,191) : Color.FromArgb(123,157,154);
        float t=moving ? (float)clock.Elapsed.TotalSeconds : 0;
        using(var orbit=new Pen(Color.FromArgb(95,glow),1.2f))
        using(var core=new Pen(glow,2.6f))
        using(var highlight=new SolidBrush(glow))
        using(var shade=new SolidBrush(Color.FromArgb(24,glow))){
            g.FillEllipse(shade,x-34,y-34,68,68);
            g.DrawEllipse(orbit,x-44,y-44,88,88);
            g.DrawEllipse(orbit,x-33,y-33,66,66);
            g.DrawPolygon(core,new[]{new PointF(x,y-20),new PointF(x+16,y),new PointF(x,y+20),new PointF(x-16,y)});
            g.DrawLine(core,x-6,y,x+6,y);
            g.DrawLine(core,x,y-6,x,y+6);
            for(int i=0;i<3;i++){
                double angle=t*1.45+i*2*Math.PI/3;
                float dotX=x+44*(float)Math.Cos(angle),dotY=y+44*(float)Math.Sin(angle);
                float radius=i==0?4:2.2f;
                g.FillEllipse(highlight,dotX-radius,dotY-radius,2*radius,2*radius);
            }
        }
    }
}
internal sealed class ActionMeter : Control {
    int percent=-1;
    internal ActionMeter(){Height=5;Dock=DockStyle.Top;DoubleBuffered=true;}
    internal void SetPercent(int value){percent=Math.Min(100,value);Visible=value>=0;Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        using(var bg=new SolidBrush(Color.FromArgb(41,61,59)))
        using(var fill=new SolidBrush(Color.FromArgb(114,237,181))){
            e.Graphics.FillRectangle(bg,ClientRectangle);
            e.Graphics.FillRectangle(fill,0,0,ClientSize.Width*Math.Max(0,percent)/100,ClientSize.Height);
        }
    }
}
internal sealed class DashboardCard : TableLayoutPanel {
    internal Color EndColor;
    internal DashboardCard(){DoubleBuffered=true;ResizeRedraw=true;}
    protected override void OnPaintBackground(PaintEventArgs e){
        if(Width<2 || Height<2)return;
        var g=e.Graphics;
        g.Clear(Parent==null?Color.FromArgb(13,24,24):Parent.BackColor);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int right=Width-1,bottom=Height-1,d=Math.Min(18,Math.Min(right,bottom));
        using(var path=new System.Drawing.Drawing2D.GraphicsPath()){
            path.AddArc(0,0,d,d,180,90);path.AddArc(right-d,0,d,d,270,90);
            path.AddArc(right-d,bottom-d,d,d,0,90);path.AddArc(0,bottom-d,d,d,90,90);path.CloseFigure();
            using(var fill=new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,BackColor,
                    EndColor.IsEmpty?BackColor:EndColor,System.Drawing.Drawing2D.LinearGradientMode.Horizontal))
                g.FillPath(fill,path);
            using(var border=new Pen(Color.FromArgb(55,80,76)))g.DrawPath(border,path);
        }
    }
}

internal class PilotButton : Button {
    bool hovered,pressed;
    protected virtual bool HasMenu { get { return false; } }
    internal PilotButton(){SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
    protected override void OnMouseEnter(EventArgs e){hovered=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hovered=false;pressed=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){pressed=true;Invalidate();base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnPaint(PaintEventArgs e){
        int width=ClientSize.Width-1,height=ClientSize.Height-1;
        if(width<8||height<8)return;
        var g=e.Graphics;g.Clear(Parent!=null?Parent.BackColor:BackColor);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color fill=!Enabled?Color.FromArgb(24,38,37):pressed?FlatAppearance.MouseDownBackColor:hovered?FlatAppearance.MouseOverBackColor:BackColor;
        using(var shape=new System.Drawing.Drawing2D.GraphicsPath()){
            int d=12;
            shape.AddArc(0,0,d,d,180,90);shape.AddArc(width-d,0,d,d,270,90);
            shape.AddArc(width-d,height-d,d,d,0,90);shape.AddArc(0,height-d,d,d,90,90);shape.CloseFigure();
            using(var brush=new SolidBrush(fill))g.FillPath(brush,shape);
            using(var border=new Pen(Focused?Color.FromArgb(117,240,181):FlatAppearance.BorderColor))g.DrawPath(border,shape);
        }
        Rectangle label=ClientRectangle;
        if(HasMenu){label.X+=10;label.Width=Math.Max(0,label.Width-32);}
        TextRenderer.DrawText(g,Text,Font,label,Enabled?ForeColor:Color.FromArgb(133,154,150),
            (HasMenu?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter)|TextFormatFlags.VerticalCenter|
            TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        if(HasMenu){
            int x=Width-14,y=Height/2;
            using(var arrow=new Pen(Enabled?ForeColor:Color.FromArgb(133,154,150),1.5f))
                g.DrawLines(arrow,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
        }
    }
}

internal static class PilotPalette {
    internal static readonly Color Base=Color.FromArgb(13,24,24), Surface=Color.FromArgb(23,38,36),
        Ink=Color.FromArgb(231,243,239), Muted=Color.FromArgb(161,191,185), Accent=Color.FromArgb(117,240,181),
        Border=Color.FromArgb(58,87,80), Hover=Color.FromArgb(36,57,53), Active=Color.FromArgb(43,71,63);

    internal static void StyleDropdown(PilotButton button) {
        button.AutoSize=false;
        button.Height=36;
        button.BackColor=Surface;
        button.ForeColor=Ink;
        button.FlatStyle=FlatStyle.Flat;
        button.FlatAppearance.BorderColor=Border;
        button.FlatAppearance.MouseOverBackColor=Hover;
        button.FlatAppearance.MouseDownBackColor=Active;
        button.AccessibleRole=AccessibleRole.ButtonDropDown;
    }
}

internal sealed class PilotCheck : CheckBox {
    internal PilotCheck() {
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int size=Math.Max(13,Font.Height-2);
        var box=new Rectangle(1,(Height-size)/2,size-1,size-1);
        Color border=Enabled&&(Checked||Focused)?PilotPalette.Accent:PilotPalette.Border;
        Color fill=Enabled&&Checked?PilotPalette.Accent:PilotPalette.Base;
        using(var brush=new SolidBrush(fill))g.FillRectangle(brush,box);
        using(var pen=new Pen(border))g.DrawRectangle(pen,box);
        if(Checked) {
            using(var mark=new Pen(Enabled?PilotPalette.Base:PilotPalette.Muted,1.6f))
                g.DrawLines(mark,new[]{new PointF(box.X+size*.22f,box.Y+size*.5f),new PointF(box.X+size*.43f,box.Y+size*.72f),
                    new PointF(box.X+size*.77f,box.Y+size*.29f)});
        }
        var text=new Rectangle(size+5,0,Math.Max(0,Width-size-5),Height);
        TextRenderer.DrawText(g,Text,Font,text,Enabled?ForeColor:PilotPalette.Muted,
            TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,text,ForeColor,BackColor);
    }
    public override Size GetPreferredSize(Size proposedSize) {
        var size=base.GetPreferredSize(proposedSize);
        size.Width+=Math.Max(3,Font.Height-10);
        return size;
    }
}

internal sealed class PilotMenu : ContextMenuStrip {
    internal PilotMenu() {
        ShowImageMargin=false;
        ShowCheckMargin=false;
        BackColor=PilotPalette.Surface;
        ForeColor=PilotPalette.Ink;
        Padding=new Padding(4);
        Renderer=new MenuRenderer();
    }
    internal void Open(Control anchor,ToolStripDropDownDirection direction,int selected=-1) {
        if(IsDisposed || anchor.IsDisposed || Visible || Items.Count==0)return;
        Font=anchor.Font;
        MinimumSize=new Size(anchor.Width,0);
        for(int index=0;index<Items.Count;index++){
            Items[index].Padding=new Padding(10,5,10,5);
            Items[index].ForeColor=index==selected?PilotPalette.Accent:PilotPalette.Ink;
        }
        int edge=direction==ToolStripDropDownDirection.AboveRight?-4:anchor.Height+4;
        Show(anchor,new Point(0,edge),direction);
    }
    sealed class MenuRenderer : ToolStripProfessionalRenderer {
        internal MenuRenderer():base(new MenuColors()){RoundedEdges=false;}
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
            if(!e.Item.Selected)return;
            var row=new Rectangle(Point.Empty,e.Item.Size);
            using(var brush=new SolidBrush(PilotPalette.Active))e.Graphics.FillRectangle(brush,row);
        }
    }
    sealed class MenuColors : ProfessionalColorTable {
        public override Color ToolStripDropDownBackground { get {return PilotPalette.Surface;} }
        public override Color MenuBorder { get {return PilotPalette.Border;} }
    }
}

internal sealed class PilotTabs : TableLayoutPanel {
    readonly TableLayoutPanel strip=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=1,Margin=Padding.Empty};
    readonly Panel frame=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(1),BackColor=PilotPalette.Border};
    readonly List<PilotButton> tabs=new List<PilotButton>();
    readonly List<Panel> pages=new List<Panel>();
    int selectedIndex=-1;

    internal PilotTabs() {
        Dock=DockStyle.Fill;
        AccessibleRole=AccessibleRole.PageTabList;
        AccessibleName="Preference categories";
        ColumnCount=1;
        RowCount=2;
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.Percent,100));
        strip.AutoSize=true;
        strip.AutoSizeMode=AutoSizeMode.GrowAndShrink;
        Controls.Add(strip,0,0);
        Controls.Add(frame,0,1);
    }
    internal Panel AddPage(string name) {
        int index=pages.Count;
        var page=new Panel {Dock=DockStyle.Fill,AutoScroll=true,BackColor=PilotPalette.Surface,Visible=false,
            AccessibleName=name+" preferences",AccessibleRole=AccessibleRole.PropertyPage};
        var button=new PilotButton {Text=name,Height=37,Dock=DockStyle.Fill,Margin=new Padding(0,0,0,8),
            AccessibleRole=AccessibleRole.PageTab,FlatStyle=FlatStyle.Flat};
        button.Click+=(o,e)=>SelectedIndex=index;
        button.PreviewKeyDown+=(o,e)=>{
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right || e.KeyCode==Keys.Home || e.KeyCode==Keys.End)e.IsInputKey=true;
        };
        button.KeyDown+=(o,e)=>{
            int next=index;
            switch(e.KeyCode){
                case Keys.Left: next=(index+tabs.Count-1)%tabs.Count;break;
                case Keys.Right: next=(index+1)%tabs.Count;break;
                case Keys.Home: next=0;break;
                case Keys.End: next=tabs.Count-1;break;
                default: return;
            }
            SelectedIndex=next;
            tabs[next].Focus();
            e.SuppressKeyPress=true;
        };
        if(index>0)tabs[index-1].Margin=new Padding(0,0,6,8);
        tabs.Add(button);
        pages.Add(page);
        strip.ColumnCount=tabs.Count;
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,1));
        strip.Controls.Add(button,index,0);
        frame.Controls.Add(page);
        if(selectedIndex<0)SelectedIndex=0;
        else UpdateTab(index);
        return page;
    }
    internal int SelectedIndex {
        get {return selectedIndex;}
        set {
            if(value<0 || value>=pages.Count || value==selectedIndex)return;
            int previous=selectedIndex;
            selectedIndex=value;
            if(previous>=0)UpdateTab(previous);
            UpdateTab(value);
        }
    }
    void UpdateTab(int index) {
        bool active=index==selectedIndex;
        var button=tabs[index];
        pages[index].Visible=active;
        button.TabStop=active;
        button.BackColor=active?PilotPalette.Active:PilotPalette.Surface;
        button.ForeColor=active?PilotPalette.Accent:PilotPalette.Muted;
        button.FlatAppearance.BorderColor=active?PilotPalette.Accent:PilotPalette.Border;
        button.FlatAppearance.MouseOverBackColor=active?PilotPalette.Active:PilotPalette.Hover;
        button.FlatAppearance.MouseDownBackColor=PilotPalette.Active;
        button.AccessibleDescription=active?"Selected category":null;
        button.Invalidate();
    }
}

internal sealed class PilotSelect : PilotButton {
    internal readonly object[] Items;
    readonly PilotMenu menu;
    int selectedIndex=-1;
    internal event EventHandler SelectedIndexChanged,SelectionChangeCommitted;
    protected override bool HasMenu { get { return true; } }
    internal PilotSelect(params object[] items){
        Items=items;
        PilotPalette.StyleDropdown(this);
        menu=new PilotMenu();
        for(int index=0;index<Items.Length;index++){
            int choice=index;
            var item=new ToolStripMenuItem(Convert.ToString(Items[index]));
            item.Click+=(o,e)=>{
                SelectedIndex=choice;
                var committed=SelectionChangeCommitted;
                if(committed!=null)committed(this,EventArgs.Empty);
            };
            menu.Items.Add(item);
        }
    }
    internal int SelectedIndex {
        get {return selectedIndex;}
        set {
            if(value==selectedIndex)return;
            selectedIndex=value>=0&&value<Items.Length?value:-1;
            Text=selectedIndex>=0?Convert.ToString(Items[selectedIndex]):"";
            var changed=SelectedIndexChanged;
            if(changed!=null)changed(this,EventArgs.Empty);
        }
    }
    internal object SelectedItem {
        get {return selectedIndex<0?null:Items[selectedIndex];}
        set {SelectedIndex=Array.IndexOf(Items,value);}
    }
    protected override void OnClick(EventArgs e){
        base.OnClick(e);
        menu.Open(this,ToolStripDropDownDirection.BelowRight,selectedIndex);
    }
    protected override void Dispose(bool disposing){
        // WinForms still uses the menu after raising Closed during item selection.
        if(disposing && menu!=null)menu.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed partial class AdvisorForm : Form {
    string game, startupMessage, savedCharacter, lastSavePath, liveCharacter, liveSaveId;
    DateTime lastSaveTime, nextSaveScan;
    readonly Func<bool> gameRunning;
    readonly Action launchGame;
    readonly Func<long> uptimeClock;
    DateTime launchUntil;
    bool liveControl, gameOpen;
    bool canStartBot, hadGame;
    PilotSession pilotSession;
    string connectionId="";
    readonly SortedDictionary<string,string> pendingCommands=new SortedDictionary<string,string>(StringComparer.Ordinal);
    long lastCommandTicks;
    readonly Button pause = new PilotButton{Text="Pause",AutoSize=true};
    readonly Button launch = new PilotButton { Text="Start Melvor",AutoSize=true };
    readonly LinkLabel loaderHelp = new LinkLabel { Text="Open Mod Loader download page",AutoSize=true };
    readonly Label hint = new Label();
    string automationState="";
    readonly Label connection = new Label();
    readonly Label activity = new Label();
    readonly Label identity = new Label();
    readonly Label nowGoal = new Label(), nowNext = new Label(), attention = new Label();
    readonly FlowLayoutPanel saleActions = new FlowLayoutPanel{AutoSize=true,WrapContents=true};
    readonly PilotButton detailsToggle = new PilotButton{Text="Details",AutoSize=true};
    bool expandedDetails;
    readonly PilotSelect focusPicker = new PilotSelect("All skills","Agility","Astrology","Beastcrafting","Cooking","Crafting",
        "Farming","Firemaking","Fishing","Fletching","Herblore","Hunting","Mining","Ranching","Runecrafting","Smithing",
        "Thieving","Woodcutting") {Width=155};
    readonly ActivityRune rune = new ActivityRune();
    readonly ActionMeter meter = new ActionMeter();
    readonly TableLayoutPanel metrics = new TableLayoutPanel();
    readonly Dictionary<string,Label> metricsValues = new Dictionary<string,Label>();
    readonly System.Windows.Forms.Timer animation = new System.Windows.Forms.Timer { Interval = 40 };
    bool updatingFocus;
    readonly TableLayoutPanel details = new TableLayoutPanel();
    readonly TableLayoutPanel readiness = new DashboardCard();
    readonly Label setupGame = new Label(), setupLoader = new Label(), setupCharacter = new Label();
    readonly Label focusLabel = new Label();
    readonly Dictionary<string,Label> values = new Dictionary<string,Label>();
    readonly Dictionary<string,Label> captions = new Dictionary<string,Label>();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
    static readonly Color Ink=PilotPalette.Ink, Secondary=PilotPalette.Muted, Accent=PilotPalette.Accent,
        Surface=PilotPalette.Surface, Base=PilotPalette.Base;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern ulong GetTickCount64();

    public AdvisorForm() : this(GameRunning,LaunchSteam) {}
    internal AdvisorForm(Func<bool> isGameRunning,Action startMelvor,Func<long> sessionClock=null) {
        gameRunning=isGameRunning;
        launchGame=startMelvor;
        uptimeClock=sessionClock??(()=> (long)GetTickCount64());
        Text="Melvor Pilot"; StartPosition=FormStartPosition.CenterScreen;
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize=new Size(865,745); MinimumSize=new Size(560,460);
        AutoScaleMode=AutoScaleMode.Dpi; Font=new Font("Segoe UI",10); BackColor=Base; ForeColor=Ink;
        game=SavedGameFolder() ?? GamePaths.Installs().FirstOrDefault();
        rune.MotionEnabled=!OptionEnabled("reduce-motion.txt");

        var root=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4, Padding=new Padding(20) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var summary=new DashboardCard { Dock=DockStyle.Fill, ColumnCount=2, AutoSize=true,
            BackColor=Surface,EndColor=Color.FromArgb(16,55,46), Padding=new Padding(23,17,17,17), Margin=new Padding(0,0,0,12) };
        summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        summary.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,ActivityRune.SizePx+10));
        var text=new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, WrapContents=false,
            AutoSize=true, Padding=new Padding(0,3,0,6),BackColor=Color.Transparent };
        var title=new Label { Text="Melvor Pilot" };
        Configure(title,11,FontStyle.Bold,Color.FromArgb(238,202,145));
        Configure(connection,10,FontStyle.Bold,Accent);
        Configure(activity,21,FontStyle.Bold,Ink);
        Configure(hint,10,FontStyle.Regular,Secondary);
        StyleButton(launch,true);
        launch.Margin=new Padding(3,10,3,4);
        launch.Click+=(o,e)=>StartMelvor();
        loaderHelp.LinkColor=loaderHelp.ActiveLinkColor=Accent;
        loaderHelp.Margin=new Padding(3,4,3,4);
        loaderHelp.LinkClicked+=(o,e)=>{
            try{Process.Start(new ProcessStartInfo("https://www.nexusmods.com/melvoridle2/mods/2"){UseShellExecute=true});}
            catch(System.ComponentModel.Win32Exception error){MessageBox.Show(this,error.Message,"Open Mod Loader download");}
        };
        Configure(identity,10,FontStyle.Regular,Secondary);
        Configure(nowGoal,11,FontStyle.Bold,Ink);
        Configure(nowNext,10,FontStyle.Regular,Secondary);
        Configure(attention,10,FontStyle.Bold,Color.FromArgb(255,205,138));
        saleActions.Controls.Add(WorkspaceButton("Review sale",ReviewSale));
        saleActions.Controls.Add(WorkspaceButton("Skip for now",()=>{
            string token=Get(workspaceState,"SaleToken");
            if(token.Length>0)SendCommand("SKIP_SALE="+token);
        }));
        text.Controls.Add(title);text.Controls.Add(connection);text.Controls.Add(nowGoal);text.Controls.Add(activity);
        text.Controls.Add(nowNext);text.Controls.Add(attention);text.Controls.Add(saleActions);text.Controls.Add(hint);
        text.Controls.Add(identity);text.Controls.Add(launch);text.Controls.Add(loaderHelp);
        summary.Controls.Add(text,0,0);
        rune.Anchor=AnchorStyles.None;
        summary.Controls.Add(rune,1,0);
        root.Controls.Add(summary,0,0);

        metrics.AutoSize=true;metrics.Dock=DockStyle.Fill;metrics.Margin=new Padding(0,0,0,10);
        foreach(var label in new[]{nowGoal,nowNext,attention}) label.Visible=false;
        saleActions.Visible=false;
        AddMetric("XP","Session XP");
        AddMetric("Goals","Goals completed");
        AddMetric("Gold","Bank gold");
        AddMetric("Uptime","Session time");
        root.Controls.Add(metrics,0,1);

        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
        readiness.Dock=DockStyle.Top;readiness.AutoSize=true;readiness.BackColor=Surface;
        readiness.Padding=new Padding(13,8,13,8);readiness.ColumnCount=2;
        readiness.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,140));
        readiness.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        AddSetupRow("Game location",setupGame,0);
        AddSetupRow("Mod loader",setupLoader,1);
        AddSetupRow("Character",setupCharacter,2);
        readiness.SizeChanged+=(o,e)=>{foreach(var row in new[]{setupGame,setupLoader,setupCharacter})row.MaximumSize=new Size(Math.Max(90,readiness.ClientSize.Width-177),0);};
        details.Dock=DockStyle.Top;details.AutoSize=true;details.ColumnCount=2;details.Padding=new Padding(14,8,9,8);details.BackColor=Surface;
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,140));details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        AddRow("Purpose","Goal");AddRow("Progress","Progress");AddRow("Next","Next action");
        AddRow("ETA","Time remaining");AddRow("Health","Health & food");AddRow("Bank","Bank capacity");
        AddRow("Priority","Bot priority");AddRow("Tools","Skill upgrade queue");AddRow("Ack","Game acknowledgement");AddRow("Warning","Settings warning");AddRow("Rates","Observed rates");AddRow("Passive","Passive skills");AddRow("Upgrade","Latest transaction");
        AddRow("Forecast","Passive deliveries");AddRow("Reservations","Reserved inventory");
        details.SizeChanged+=(o,e)=>{int width=Math.Max(100,details.ClientSize.Width-155);foreach(var label in values.Values)label.MaximumSize=new Size(width,0);};
        summary.SizeChanged+=(o,e)=>{
            var width=new Size(Math.Max(100,summary.ClientSize.Width-185),0);
            foreach(var label in new[]{activity,identity,hint,nowGoal,nowNext,attention}) label.MaximumSize=width;
            saleActions.MaximumSize=width;
        };
        scroll.Controls.Add(details);scroll.Controls.Add(meter);scroll.Controls.Add(readiness);root.Controls.Add(scroll,0,2);
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,Padding=new Padding(0,8,0,0)};
        pause.Click+=(o,e)=>SendCommand(automationState=="Stop pending"?"RETRY_STOP":automationState=="Paused"?"RESUME":"PAUSE");
        StyleButton(pause);
        focusPicker.AccessibleName="Skill focus";
        focusPicker.BackColor=Surface;focusPicker.ForeColor=Ink;focusPicker.Margin=new Padding(5,7,8,0);
        focusPicker.SelectedIndex=0;
        focusPicker.SelectionChangeCommitted+=(o,e)=>{if(!updatingFocus && focusPicker.SelectedItem!=null)SendCommand("FOCUS="+focusPicker.SelectedItem);};
        focusLabel.Text="Skill focus";focusLabel.AutoSize=true;focusLabel.ForeColor=Secondary;focusLabel.Margin=new Padding(12,13,0,0);
        buttons.Controls.Add(pause);buttons.Controls.Add(focusLabel);buttons.Controls.Add(focusPicker);
        var automation=new PilotButton {Text="Preferences",AutoSize=true};
        var goals=new PilotButton {Text="Goals and decisions",AutoSize=true};
        StyleButton(goals);
        goals.Click+=(o,e)=>ShowWorkspace();
        StyleButton(automation);
        automation.Click+=(o,e)=>ShowAutomation();
        StyleButton(detailsToggle);
        detailsToggle.Click+=(o,e)=>{expandedDetails=!expandedDetails;detailsToggle.Text=expandedDetails?"Hide details":"Details";RefreshData();};
        buttons.Controls.Add(goals);buttons.Controls.Add(automation);buttons.Controls.Add(detailsToggle);
        var more=new PilotButton {Text="More",AutoSize=true};
        StyleButton(more);
        var menu=new PilotMenu();
        more.ContextMenuStrip=menu;
        menu.Items.Add("Activity log",null,(o,e)=>ShowHistory());
        menu.Items.Add("Settings",null,(o,e)=>ShowSettings());
        menu.Items.Add("Copy diagnostics",null,(o,e)=>CopyDiagnostics());
        menu.Items.Add("Check for updates",null,(o,e)=>CheckPilotUpdates(true));
        menu.Items.Add("About",null,(o,e)=>ShowWelcome(false));
        more.Click+=(o,e)=>menu.Open(more,ToolStripDropDownDirection.AboveRight);
        buttons.Controls.Add(more);
        FormClosed+=(o,e)=>menu.Dispose();
        root.Controls.Add(buttons,0,3);Controls.Add(root);
        Shown+=(o,e)=>{RefreshData();timer.Start();};
        timer.Tick+=(o,e)=>{RefreshData();TryInstallPendingUpdate();};
        animation.Tick+=(o,e)=>{if(WindowState!=FormWindowState.Minimized&&rune.IsAnimating)rune.Invalidate();};
        animation.Start();
        FormClosed+=(o,e)=>{EndPilotSession();timer.Dispose();animation.Dispose();};
        Disposed+=(o,e)=>EndPilotSession();
    }
    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        if(!Equals(TryReadSetting("welcome-seen.txt"),"1") && launchGame==LaunchSteam)
            BeginInvoke(new Action(()=>ShowWelcome(true)));
    }

    void ShowWelcome(bool firstRun) {
        using(var dialog=new Form {
            Text=firstRun?"Welcome to Melvor Pilot":"About Melvor Pilot",Icon=Icon,
            ClientSize=new Size(550,440),MinimumSize=new Size(470,390),StartPosition=FormStartPosition.CenterParent,
            BackColor=Base,ForeColor=Ink,Font=Font,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false
        }) {
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(20)};
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var scroll=new Panel {Dock=DockStyle.Fill,AutoScroll=true};
            var content=new TableLayoutPanel {Dock=DockStyle.Top,ColumnCount=1,AutoSize=true};
            voidLabel(content,"Melvor Pilot",22,Ink);
            string version=typeof(AdvisorForm).Assembly.GetName().Version.ToString(3);
            voidLabel(content,"Version "+version,10,Accent);
            voidLabel(content,"Unofficial skilling automation for Melvor Idle 2 on Windows and Steam.",10,Secondary);
            voidLabel(content,"Getting started",14,Ink);
            voidLabel(content,"1. Install Melvor Mod Loader in your Melvor Idle 2 game folder. Use Settings to locate Melvor2.exe if Pilot can't find it.",10,Secondary);
            voidLabel(content,"2. Close the game, then click Start Melvor in Pilot. Pilot installs its mod and connects to a loaded character. Select a character in-game if prompted.",10,Secondary);
            voidLabel(content,"3. Open Preferences to choose your priorities and sales limits. Automation starts after the character loads unless Start paused is enabled in Settings.",10,Secondary);
            voidLabel(content,"Pause or close Pilot to stop automation. If Melvor is already open, use Start bot to begin a new session. Use Activity log for recent decisions.",10,Secondary);
            scroll.SizeChanged+=(o,e)=>{
                foreach(Control row in content.Controls) row.MaximumSize=new Size(Math.Max(150,scroll.ClientSize.Width-22),0);
            };
            scroll.Controls.Add(content);
            root.Controls.Add(scroll,0,0);
            var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,8,0,0)};
            var close=new PilotButton {Text=firstRun?"Get started":"Close",AutoSize=true,DialogResult=DialogResult.OK};
            StyleButton(close,true);
            footer.Controls.Add(close);
            if(!firstRun) {
                var history=new PilotButton {Text="Version history",AutoSize=true};
                StyleButton(history);
                history.Click+=(o,e)=>ShowVersionHistory(dialog);
                footer.Controls.Add(history);
            }
            root.Controls.Add(footer,0,1);
            dialog.Controls.Add(root);
            dialog.AcceptButton=close;
            dialog.CancelButton=close;
            dialog.ShowDialog(this);
        }
        if(firstRun) {
            try { WriteSetting("welcome-seen.txt","1"); }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
    }

    void ShowVersionHistory(Form owner) {
        using(var stream=typeof(AdvisorForm).Assembly.GetManifestResourceStream("CHANGELOG.txt"))
        using(var reader=new StreamReader(stream))
        using(var dialog=new Form {
            Text="Version history",Icon=Icon,ClientSize=new Size(650,505),MinimumSize=new Size(430,300),
            StartPosition=FormStartPosition.CenterParent,BackColor=Base,ForeColor=Ink,Font=Font,
            MinimizeBox=false,ShowInTaskbar=false
        }) {
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(20)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            voidLabel(root,"Melvor Pilot version history",18,Accent);
            var notes=new RichTextBox {
                AccessibleName="Release notes",Dock=DockStyle.Fill,ReadOnly=true,DetectUrls=false,
                BorderStyle=BorderStyle.None,BackColor=Surface,ForeColor=Ink,Font=Font,
                Text=reader.ReadToEnd()
            };
            root.Controls.Add(notes,0,1);
            var close=new PilotButton {Text="Close",AutoSize=true,Anchor=AnchorStyles.Right,DialogResult=DialogResult.Cancel};
            StyleButton(close,true);
            root.Controls.Add(close,0,2);
            dialog.Controls.Add(root);
            dialog.CancelButton=close;
            dialog.Shown+=(o,e)=>notes.Focus();
            dialog.ShowDialog(owner);
        }
    }

    static void voidLabel(TableLayoutPanel content,string text,float size,Color color) {
        var label=new Label {Text=text,AutoSize=true,MaximumSize=new Size(485,0),ForeColor=color,
            Font=new Font("Segoe UI",size,size>=14?FontStyle.Bold:FontStyle.Regular),Margin=new Padding(0,0,0,9)};
        content.Controls.Add(label);
    }

    static void StyleButton(Button button,bool primary=false) {
        button.BackColor=primary?Accent:Surface;
        button.ForeColor=primary?Base:Ink;
        button.FlatStyle=FlatStyle.Flat;
        button.FlatAppearance.BorderColor=primary?Accent:Color.FromArgb(58,87,80);
        button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(159,249,207):Color.FromArgb(36,57,53);
        button.FlatAppearance.MouseDownBackColor=primary?Color.FromArgb(92,209,155):Color.FromArgb(43,71,63);
        button.Padding=new Padding(8,4,8,4);
    }
    void AddSetupRow(string title,Label value,int row) {
        var caption=new Label { Text=title };
        Configure(caption,10,FontStyle.Bold,Secondary);Configure(value,11,FontStyle.Regular,Ink);
        caption.Margin=value.Margin=new Padding(3,6,3,6);
        readiness.Controls.Add(caption,0,row);readiness.Controls.Add(value,1,row);
    }
    static void Configure(Label label,float size,FontStyle style,Color color) {
        label.Font=new Font("Segoe UI",size,style);label.ForeColor=color;label.AutoSize=true;
        label.UseMnemonic=false;label.Margin=new Padding(3,4,3,4);label.Anchor=AnchorStyles.Top|AnchorStyles.Left;
    }
    void AddMetric(string key,string title) {
        int col=metrics.ColumnCount++;
        metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
        var card=new DashboardCard { Dock=DockStyle.Fill,AutoSize=true,ColumnCount=1,
             BackColor=Surface,Padding=new Padding(12,7,5,7),Margin=new Padding(0,0,col==3?0:8,0) };
        var caption=new Label { Text=title };
        var value=new Label { Text="-" };
        Configure(caption,9,FontStyle.Regular,Secondary);
        Configure(value,19,FontStyle.Bold,Ink);
        card.Controls.Add(caption,0,0);card.Controls.Add(value,0,1);
        metrics.Controls.Add(card,col,0);metricsValues.Add(key,value);
    }
    void AddRow(string key,string title) {
        int row=values.Count;
        var caption=new Label{Text=title};
        var value=new Label();
        Configure(caption,10,FontStyle.Bold,Secondary);Configure(value,11,FontStyle.Regular,Ink);
        caption.Margin=value.Margin=new Padding(3,5,3,5);captions.Add(key,caption);values.Add(key,value);
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));details.Controls.Add(caption,0,row);details.Controls.Add(value,1,row);
    }
    internal void RefreshData() {
        try {
            gameOpen=gameRunning();
            canStartBot=false;
            if(gameOpen && pilotSession!=null) hadGame=true;
            if(gameOpen)launchUntil=DateTime.MinValue;
            bool launching=!gameOpen && DateTime.UtcNow<launchUntil;
            if(!gameOpen) {
                if(pilotSession!=null && (hadGame || !launching)) EndPilotSession();
                Waiting(launching?"Launching":"Ready",
                    launching?"Opening Melvor Idle 2":"Melvor is closed",
                    startupMessage??(game==null?"Choose the Melvor Idle 2 game folder to get started.":"Start through Steam when you're ready."));
                return;
            }
            var file=new FileInfo(GamePaths.LiveFile);
            if(!file.Exists){Waiting("Connecting","Melvor is open",startupMessage??"Open a character to connect. If the mod is missing, close Melvor and use Start Melvor.");return;}
            double age=(DateTime.UtcNow-file.LastWriteTimeUtc).TotalSeconds;
            if(age < -1 || age >= 10){Waiting("Disconnected","Waiting for Melvor",startupMessage??"Open a character to reconnect. If the connection stays offline, restart Melvor using the dashboard.");return;}
            if(file.Length>512*1024){Waiting("Connecting","Waiting for a status update","The last update could not be read.");return;}
            var lines=File.ReadAllLines(file.FullName,Encoding.UTF8);
            if(lines.Length==0 || lines[0]!=PilotSession.Protocol){Waiting("Mod update needed","Update the game connection","Close Melvor. Start Melvor will install the matching mod before launch.");return;}
            var data=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string line in lines.Skip(1)){int pos=line.IndexOf('=');if(pos>0)data[line.Substring(0,pos)]=line.Substring(pos+1);}
            if(Get(data,"ModBuild")!=PilotSession.Build || PilotSession.PairId.Length==0 || Get(data,"PairId")!=PilotSession.PairId) {
                Waiting("Mod update needed","Melvor is running an older or different Pilot mod",
                    "Close Melvor, then click Start Melvor in Pilot to install the matching mod.");
                return;
            }
            string state;
            if(!data.TryGetValue("State",out state)||String.IsNullOrWhiteSpace(state)){Waiting("Connecting","Waiting for automation","The game has not sent a complete status update yet.");return;}
            canStartBot=pilotSession==null;
            if(state=="Connecting"){Waiting("Connecting","Waiting for character",startupMessage??Get(data,"Activity"));return;}
            if(pilotSession==null) {
                Waiting("Ready","Bot ready to start",startupMessage??"Melvor is open. Click Start bot to begin a new session.");
                workspaceState=data;
                identity.Text=Get(data,"Character");
                return;
            }
            if(Get(data,"PilotSession")!=pilotSession.Id) {
                Waiting("Starting","Starting a new session","Waiting for Melvor to acknowledge this session.");
                return;
            }
            startupMessage=null;
            workspaceState=data;
            string currentConnection=Get(data,"ConnectionId");
            if(connectionId!=currentConnection) pendingCommands.Clear();
            connectionId=currentConnection;
            liveControl=connectionId.Length>0;
            automationState=state;
            pause.Text=state=="Stop pending"?"Retry stop":state=="Paused"?"Resume bot":"Pause bot";
            pause.Enabled=liveControl && state!="Stopping";
            bool queueOnly=Get(data,"QueueOnly")=="1";
            focusPicker.Enabled=liveControl && !queueOnly;
            launch.Visible=false;loaderHelp.Visible=false;hint.Visible=false;metrics.Visible=expandedDetails;
            readiness.Visible=false;
            pause.Visible=focusPicker.Visible=focusLabel.Visible=true;
            string ackId=Get(data,"AckId");
            long commandExpiryTicks;
            foreach(string id in pendingCommands.Keys.Where(id=>String.CompareOrdinal(id,ackId)<=0 ||
                (id.Length>19 && Int64.TryParse(id.Substring(0,19),out commandExpiryTicks) && DateTime.UtcNow.Ticks-commandExpiryTicks>TimeSpan.FromMinutes(2).Ticks)).ToArray())
                pendingCommands.Remove(id);
            pause.Enabled=pause.Enabled && !pendingCommands.Values.Any(command=>command=="PAUSE" || command=="RESUME");
            connection.Text=state+"   /   Live"+(pendingCommands.Count>0?"   /   "+pendingCommands.Count+" pending":"");activity.Text=Get(data,"Activity");
            string goal=Get(data,"Purpose"), following=Get(data,"Next"), lane=Get(data,"Lane");
            string fundingStock=Get(data,"FundingStock");
            if(fundingStock.Length>0) following+="  |  "+fundingStock;
            nowGoal.Text=goal.Length>0?"Goal  "+goal:"";
            nowNext.Text=following.Length>0?"Next  "+following:"";
            nowGoal.Visible=goal.Length>0;
            nowNext.Visible=following.Length>0;
            saleActions.Visible=liveControl && Get(data,"SaleToken").Length>0 && state!="Paused" && state!="Dry run";
            string blocker=Get(data,"QueueRows").Split('\u001e').Select(row=>row.Split('\u001f'))
                .Where(row=>row.Length==3 && row[1]=="Needs you").Select(row=>row[2]).FirstOrDefault();
            if(String.IsNullOrEmpty(blocker)) blocker=Get(data,"Blocker");
            attention.Text=saleActions.Visible?"Needs attention  Bank sale approval":String.IsNullOrEmpty(blocker)?"":"Needs attention  "+blocker;
            attention.Visible=attention.Text.Length>0;
            rune.SetState(state);
            int percent;
            meter.SetPercent(Int32.TryParse(Get(data,"Percent"),out percent)?percent:-1);
            foreach(var metric in metricsValues){
                string value=Get(data,metric.Key);
                long started;
                if(metric.Key=="Uptime" && Int64.TryParse(Get(data,"SessionStartedTick"),NumberStyles.None,CultureInfo.InvariantCulture,out started)
                    && started>0) {
                    long now=uptimeClock();
                    if(now>=started) {
                        var elapsed=TimeSpan.FromMilliseconds(now-started);
                        value=String.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00}",
                            (long)elapsed.TotalHours,elapsed.Minutes,elapsed.Seconds);
                    }
                }
                metric.Value.Text=value.Length>0?value:"-";
            }
            string character=Get(data,"Character"),focus=Get(data,"Focus");
            liveCharacter=character;
            liveSaveId=Get(data,"SaveId");
            updatingFocus=true;
            if(focusPicker.Items.Contains(focus))focusPicker.SelectedItem=focus;
            updatingFocus=false;
            if(lane=="Routine work") lane=Get(data,"Priority");
            identity.Text=String.Join("   |   ",new[]{character,lane,queueOnly?"Queue only":focus.Length>0?"Training focus: "+focus:""}.Where(s=>s.Length>0));
            details.Visible=true;
            foreach(var pair in values){
                string text=Get(data,pair.Key).Replace("\t",Environment.NewLine);pair.Value.Text=text;
                bool primary=pair.Key=="Progress" || pair.Key=="ETA" || pair.Key=="Health" || pair.Key=="Bank";
                pair.Value.Visible=captions[pair.Key].Visible=text.Length>0 && (expandedDetails || primary);
            }
        }catch(IOException){Waiting("Reconnecting","Waiting for Melvor","The dashboard will retry automatically.");}
        catch(UnauthorizedAccessException){Waiting("Connection unavailable","Game status unavailable","Check Windows access to the automation data.");}
    }
    static string Get(Dictionary<string,string> data,string key){string text;return data.TryGetValue(key,out text)?text:"";}
    void Waiting(string state,string headline,string message) {
        workspaceState.Clear();
        nowGoal.Visible=nowNext.Visible=attention.Visible=saleActions.Visible=false;
        liveControl=false;pause.Enabled=focusPicker.Enabled=false;
        pause.Visible=focusPicker.Visible=focusLabel.Visible=false;
        launch.Visible=!gameOpen||canStartBot;
        launch.Enabled=DateTime.UtcNow>=launchUntil;
        launch.Text=gameOpen?"Start bot":game==null?"Choose game folder":launch.Enabled?"Start Melvor":"Starting...";
        hint.Text=message;hint.Visible=true;metrics.Visible=false;
        readiness.Visible=true;
        bool loaderInstalled=game!=null&&HasLoader(game);
        loaderHelp.Visible=!gameOpen&&game!=null&&!loaderInstalled;
        setupGame.Text=game==null?"Choose the game folder":new DirectoryInfo(game).Name+"  |  "+Path.GetPathRoot(game);
        setupLoader.Text=game==null?"Waiting for game folder":loaderInstalled?"Installed":"Melvor Mod Loader required";
        string preferred=TryReadSetting("character.txt");
        setupCharacter.Text=preferred.Length>0?preferred+" (preferred)":"Use most recent save";
        rune.SetState(state);meter.SetPercent(-1);
        foreach(var metric in metricsValues.Values)metric.Text="-";
        connection.Text=state;activity.Text=headline;details.Visible=false;
        foreach(var value in values.Values)value.Text="";
        if(DateTime.UtcNow>=nextSaveScan){
            nextSaveScan=DateTime.UtcNow.AddSeconds(2);
            try {
                var path=GamePaths.Saves().FirstOrDefault();
                if(game!=null && path!=null) {
                    var modified=File.GetLastWriteTimeUtc(path);
                    if(path!=lastSavePath || modified!=lastSaveTime){
                        var save=Snapshot.Load(path,game);
                        savedCharacter=String.Format("Last save   {0}   |   Total level {1}   |   {2:N0} GP   |   {3:g}",save.Character,save.TotalLevel,save.Gold,modified.ToLocalTime());
                        lastSavePath=path;lastSaveTime=modified;
                    }
                }else savedCharacter=null;
            } catch(Exception) {savedCharacter=null;lastSavePath=null;}
        }
        identity.Text=savedCharacter??"";
    }
    static string StateFile(string name) { return Path.Combine(Path.GetDirectoryName(GamePaths.LiveFile),name); }
    static string ReadSetting(string name) {
        var path=StateFile(name);
        return File.Exists(path)?File.ReadAllText(path,Encoding.UTF8).Trim():"";
    }
    static string TryReadSetting(string name) {
        try { return ReadSetting(name); }
        catch(IOException) { return ""; }
        catch(UnauthorizedAccessException) { return ""; }
    }
    static void WriteSetting(string name,string value) {
        var path=StateFile(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllText(temporary,value,new UTF8Encoding(false));PublishTemp(temporary,path); }
        finally { if(File.Exists(temporary))File.Delete(temporary); }
    }
    void ShowAutomation() {
        try {
            long legacy;
            Int64.TryParse(TryReadSetting("gold-floor.txt"),NumberStyles.None,CultureInfo.InvariantCulture,out legacy);
            string profile=ProfileFile(AutomationOptions.FileName);
            var config=ReadProfileOptions(profile,legacy);
            using(var dialog=new Form {Text="Automation preferences",ClientSize=new Size(662,610),MinimumSize=new Size(580,495),
                   BackColor=Base,ForeColor=Ink,Font=Font,Icon=Icon,StartPosition=FormStartPosition.CenterParent,
                   MinimizeBox=false,MaximizeBox=false,AutoScaleMode=AutoScaleMode.Dpi}) {
                var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(18)};
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var header=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,ColumnCount=1,RowCount=2,Margin=new Padding(0,0,0,12)};
                header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                var title=new Label {Text="Preferences",Dock=DockStyle.Fill,Margin=new Padding(0,0,0,2)};
                Configure(title,19,FontStyle.Bold,Ink);
                var identity=new Label {Text=ProfileCaption(true),Dock=DockStyle.Fill,Margin=Padding.Empty,AutoEllipsis=true,
                    AccessibleName=ProfileCaption(true)};
                Configure(identity,10,FontStyle.Regular,Secondary);
                identity.AutoSize=false;identity.Height=23;
                header.Controls.Add(title,0,0);header.Controls.Add(identity,0,1);
                root.Controls.Add(header,0,0);
                var tabs=new PilotTabs {Margin=Padding.Empty};
                root.Controls.Add(tabs,0,1);
                TableLayoutPanel form=null;
                int row=0;
                Action<string> tab=name=>{
                    var page=tabs.AddPage(name);
                    form=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(12,4,12,12)};
                    form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,57));
                    form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,43));
                    page.Controls.Add(form);row=0;
                };
                Action<string,Control> add=(label,control)=>{
                    var caption=new Label {Text=label};
                    Configure(caption,10,FontStyle.Regular,Secondary);
                    caption.Margin=new Padding(4,8,3,3);
                    control.Margin=new Padding(3,4,3,4);
                    form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    form.Controls.Add(caption,0,row);form.Controls.Add(control,1,row++);
                };
                Action<string> section=text=>{
                    var heading=new Label {Text=text};
                    Configure(heading,11,FontStyle.Bold,Ink);heading.Margin=new Padding(4,14,3,3);
                    form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    form.Controls.Add(heading,0,row++);form.SetColumnSpan(heading,2);
                };
                Func<string,long,int,long,NumericUpDown> number=(label,value,min,max)=>{
                    var input=new NumericUpDown {Minimum=min,Maximum=max,Value=value,ThousandsSeparator=true,
                        Width=160,BackColor=Surface,ForeColor=Ink,AccessibleName=label};
                    add(label,input);return input;
                };
                var commits=new List<Action>();
                Func<string,bool,Action<bool>,CheckBox> flag=(label,value,set)=>{
                    var input=new PilotCheck {Text=label,Checked=value,AutoSize=true,ForeColor=Ink,Margin=new Padding(4,4,3,4)};
                    form.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    form.Controls.Add(input,0,row++);form.SetColumnSpan(input,2);
                    commits.Add(()=>set(input.Checked));
                    return input;
                };
                tab("Goals");
                section("All skills progression");
                var priority=new PilotSelect(AutomationOptions.Priorities) {Width=178,AccessibleName="Bot priority"};
                priority.SelectedItem=config.Priority;
                add("Priority after unlocks and passive upgrades",priority);
                var description=new Label {AutoSize=true,Margin=new Padding(4,6,4,8)};
                Configure(description,10,FontStyle.Regular,Secondary);
                form.RowStyles.Add(new RowStyle(SizeType.AutoSize));form.Controls.Add(description,0,row++);form.SetColumnSpan(description,2);
                var goalsPage=form;
                Action wrapDescription=()=>description.MaximumSize=new Size(Math.Max(1,goalsPage.ClientSize.Width-goalsPage.Padding.Horizontal-description.Margin.Horizontal),0);
                goalsPage.ClientSizeChanged+=(o,e)=>wrapDescription();
                flag("Resume automation after the queue completes",config.ResumeAfterQueue,v=>config.ResumeAfterQueue=v);
                var focusHelp=new Label {Text="Selecting one skill pauses a flexible queue. To run only your saved goals in order, enable Queue only in Goals and decisions.",
                    Margin=new Padding(4,4,4,8)};
                Configure(focusHelp,10,FontStyle.Regular,Secondary);
                form.RowStyles.Add(new RowStyle(SizeType.AutoSize));form.Controls.Add(focusHelp,0,row++);form.SetColumnSpan(focusHelp,2);
                goalsPage.ClientSizeChanged+=(o,e)=>focusHelp.MaximumSize=description.MaximumSize;
                section("Upgrades and passive skills");
                flag("Buy and prepare skill upgrades",config.Tools,v=>config.Tools=v);
                flag("Take Astrology detours when they pay off",config.Astrology,v=>config.Astrology=v);
                flag("Maintain Farming plots and crops",config.Farming,v=>config.Farming=v);
                flag("Build and upgrade Farming plots",config.FarmingUpgrades,v=>config.FarmingUpgrades=v);
                flag("Maintain Ranching animals and enclosures",config.Ranching,v=>config.Ranching=v);
                flag("Build and upgrade Ranching facilities",config.RanchingUpgrades,v=>config.RanchingUpgrades=v);
                var buyAnimals=flag("Buy Ranching animals automatically",config.BuyRanchAnimals,v=>config.BuyRanchAnimals=v);
                buyAnimals.Margin=new Padding(20,4,3,4);
                flag("Run queued goals before automatic progression",config.QueueFirst,v=>config.QueueFirst=v);
                tab("Spending");
                section("Gold and bank sales");
                var floor=number("Gold to keep",config.GoldFloor,0,1000000000000L);
                var target=number("GP mode wallet target (0 = no target)",config.GoldTarget,0,1000000000000L);
                var reserve=number("Base item reserve when selling",config.ItemReserve,0,100000);
                Action describe=()=>{
                    target.Enabled=Equals(priority.SelectedItem,"GP per hour");
                    switch(priority.SelectedIndex){
                        case 1: description.Text="Train for the highest estimated XP per hour within your skill focus.";break;
                        case 2: description.Text="Work toward the wallet target using the highest estimated GP per hour. Bank-space protection can still take priority.";break;
                        case 3: description.Text="After skill unlocks and passive upgrades, prioritize remaining shop upgrades.";break;
                        case 4: description.Text="After skill unlocks and passive upgrades, prioritize passive setup and supplies.";break;
                        default: description.Text="Unlock skills first, upgrade Farming and Ranching second, then pursue other progression.";break;
                    }
                };
                priority.SelectedIndexChanged+=(o,e)=>describe();describe();
                var sell=flag("Sell eligible bank surplus",config.Sales,v=>config.Sales=v);
                var sellOther=flag("Include unclassified items (lock valuables first)",config.SellOtherSurplus,v=>config.SellOtherSurplus=v);
                sellOther.Enabled=sell.Checked;
                sell.CheckedChanged+=(o,e)=>sellOther.Enabled=sell.Checked;
                flag("Run activities to earn gold",config.EarnGold,v=>config.EarnGold=v);
                flag("Require approval for bank sales",config.ApproveSales,v=>config.ApproveSales=v);
                add("Item protection and reserves",WorkspaceButton("Edit item rules",()=>ShowItemRules(dialog,config)));
                section("Bank capacity");
                flag("Prepare and expand bank space",config.BankSpace,v=>config.BankSpace=v);
                var prepare=number("Prepare bank expansion at free slots",config.BankPrepareAt,0,100);
                var buy=number("Buy bank expansion at free slots",config.BankBuyAt,0,100);
                tab("Safety");
                section("Health and food");
                var risky=new PilotSelect("Neither","Thieving only","Agility only","Thieving and Agility")
                    {Width=178,AccessibleName="Activities that can cost HP"};
                risky.SelectedIndex=(config.Thieving?1:0)+(config.Agility?2:0);
                add("Activities that can cost HP",risky);
                commits.Add(()=>{
                    config.Thieving=(risky.SelectedIndex&1)!=0;
                    config.Agility=(risky.SelectedIndex&2)!=0;
                });
                flag("Restock healing food automatically",config.Restock,v=>config.Restock=v);
                section("Execution");
                flag("Dry run (preview without taking actions)",config.DryRun,v=>config.DryRun=v);
                flag("Keep the current toolbelt loadout",config.LockLoadout,v=>config.LockLoadout=v);
                flag("Equip compatible permanent tools in empty slots",config.AutoToolbelt,v=>config.AutoToolbelt=v);
                var offline=number("Offline planning horizon (hours)",config.OfflineHours,1,72);
                section("Thieving");
                var theft=new PilotSelect(new[]{"Special targets","XP","GP","Specific loot"}) {Width=178,AccessibleName="Thieving priority"};
                theft.SelectedItem=config.ThievingPriority;
                add("Thieving priority",theft);
                var loot=new TextBox {Width=178,BackColor=Surface,ForeColor=Ink,MaxLength=160,Text=config.ThievingTarget};
                add("Loot item name or ID",loot);
                var limit=number("Maximum equipped consumable tools",config.ThievingToolLimit,0,100000);
                section("Fishing");
                var bait=new TextBox {Width=178,BackColor=Surface,ForeColor=Ink,MaxLength=160,Text=config.FishingBait};
                add("Preferred bait name or ID",bait);
                var batch=number("Maximum crafting runs per batch",config.CraftBatch,1,200);
                tab("Profiles");
                add("Restore saved preferences",WorkspaceButton("Import",()=>{
                    if(TransferPreferences(dialog,profile,true)) dialog.Close();
                }));
                add("Back up saved preferences",WorkspaceButton("Export",()=>TransferPreferences(dialog,profile,false)));
                var controls=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=false,FlowDirection=FlowDirection.RightToLeft,
                    Padding=new Padding(0,9,0,0),Margin=Padding.Empty};
                var save=new PilotButton {Text="Apply preferences",AutoSize=true};
                var cancel=new PilotButton {Text="Cancel",AutoSize=true,DialogResult=DialogResult.Cancel};
                StyleButton(save,true);StyleButton(cancel);
                save.Click+=(o,e)=>{
                    if(buy.Value>prepare.Value){MessageBox.Show(dialog,"Prepare for an expansion at the same or a higher number of free slots than the purchase threshold.","Bank expansion");return;}
                    config.Priority=(string)priority.SelectedItem;
                    config.GoldFloor=(long)floor.Value;config.GoldTarget=(long)target.Value;config.ItemReserve=(int)reserve.Value;
                    config.BankPrepareAt=(int)prepare.Value;config.BankBuyAt=(int)buy.Value;config.CraftBatch=(int)batch.Value;
                    config.OfflineHours=(int)offline.Value;config.ThievingToolLimit=(int)limit.Value;
                    config.ThievingPriority=(string)theft.SelectedItem;config.ThievingTarget=loot.Text.Trim();
                    config.FishingBait=bait.Text.Trim();
                    foreach(var commit in commits)commit();
                    try { WriteSetting(profile,config.Serialize());dialog.DialogResult=DialogResult.OK; }
                    catch(Exception error) { MessageBox.Show(dialog,error.Message,"Save preferences"); }
                };
                controls.Controls.Add(save);controls.Controls.Add(cancel);root.Controls.Add(controls,0,2);
                dialog.Controls.Add(root);dialog.AcceptButton=save;dialog.CancelButton=cancel;
                dialog.Load+=(o,e)=>{
                    var area=Screen.FromControl(this).WorkingArea;
                    int width=Math.Min(dialog.Width,area.Width),height=Math.Min(dialog.Height,area.Height);
                    if(width==dialog.Width && height==dialog.Height && area.Contains(dialog.Bounds))return;
                    dialog.MinimumSize=new Size(Math.Min(dialog.MinimumSize.Width,width),Math.Min(dialog.MinimumSize.Height,height));
                    int left=Math.Max(area.Left,Math.Min(dialog.Left,area.Right-width));
                    int top=Math.Max(area.Top,Math.Min(dialog.Top,area.Bottom-height));
                    dialog.Bounds=new Rectangle(left,top,width,height);
                };
                dialog.ShowDialog(this);
            }
        } catch(Exception error) { MessageBox.Show(this,error.Message,"Automation preferences"); }
    }
    void ShowSettings() {
        try {
            using(var dialog=new Form { Text="Automation settings",ClientSize=new Size(540,425),MinimumSize=new Size(520,405),
                       StartPosition=FormStartPosition.CenterParent,BackColor=Base,ForeColor=Ink,Font=Font,MinimizeBox=false,MaximizeBox=false }) {
                var root=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(16),AutoScroll=true};
                string selectedFolder=game;
                var folder=new TextBox {Width=440,ReadOnly=true,Text=selectedFolder??""};
                var browse=new PilotButton {Text="Choose game folder...",AutoSize=true};
                StyleButton(browse);
                browse.Click+=(o,e)=>{var selected=ChooseGameFolder();if(selected!=null){selectedFolder=selected;folder.Text=selected;}};
                var character=new TextBox {Width=425,Text=ReadSetting("character.txt")};
                var useCurrent=new PilotButton {Text="Use current character",AutoSize=true,Enabled=gameOpen&&!String.IsNullOrEmpty(liveCharacter)};
                StyleButton(useCurrent);
                string storedId=ReadSetting("save-id.txt");
                string pinnedId=storedId;
                character.TextChanged+=(o,e)=>pinnedId="";
                useCurrent.Click+=(o,e)=>{character.Text=liveCharacter;pinnedId=liveSaveId;};
                var startPaused=new CheckBox{Text="Start Melvor with the bot paused",Checked=OptionEnabled("start-paused.txt"),AutoSize=true};
                var reducedMotion=new CheckBox{Text="Reduce dashboard animation",Checked=!rune.MotionEnabled,AutoSize=true};
                var save=new PilotButton {Text="Save settings",AutoSize=true,DialogResult=DialogResult.OK};
                StyleButton(save,true);
                root.Controls.Add(new Label{Text="Melvor Idle 2 game folder",AutoSize=true});
                root.Controls.Add(folder);root.Controls.Add(browse);
                root.Controls.Add(new Label{Text="Preferred character (blank uses the latest save)",AutoSize=true,Margin=new Padding(3,10,3,3)});
                root.Controls.Add(character);root.Controls.Add(useCurrent);
                root.Controls.Add(startPaused);root.Controls.Add(reducedMotion);
                root.Controls.Add(save);dialog.Controls.Add(root);dialog.AcceptButton=save;
                if(dialog.ShowDialog(this)==DialogResult.OK) {
                    WriteSetting("game-folder.txt",selectedFolder??"");
                    game=selectedFolder;
                    WriteSetting("character.txt",character.Text.Trim());
                    WriteSetting("save-id.txt",pinnedId??"");
                    WriteSetting("start-paused.txt",startPaused.Checked?"1":"0");
                    WriteSetting("reduce-motion.txt",reducedMotion.Checked?"1":"0");
                    rune.MotionEnabled=!reducedMotion.Checked;rune.Invalidate();
                    startupMessage=null;
                    RefreshData();
                }
            }
        } catch(Exception error){MessageBox.Show(this,error.Message,"Automation settings");}
    }
    void ShowHistory() {
        using(var dialog=new Form { Text="Automation activity",ClientSize=new Size(780,410),
                   StartPosition=FormStartPosition.CenterParent,BackColor=Base,ForeColor=Ink,Font=Font }) {
            var log=new TextBox { Dock=DockStyle.Fill, Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Vertical,
                WordWrap=true, ForeColor=Ink, BackColor=Surface,Font=new Font("Consolas",10) };
            var toolbar=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(5)};
            var follow=new CheckBox {Text="Follow live activity",AutoSize=true,Checked=true,Margin=new Padding(8,12,10,3)};
            var refresh=new PilotButton {Text="Refresh",AutoSize=true};
            var copy=new PilotButton {Text="Copy log",AutoSize=true};
            StyleButton(refresh);StyleButton(copy);
            toolbar.Controls.Add(follow);toolbar.Controls.Add(refresh);toolbar.Controls.Add(copy);
            Action read=()=>{
                string content;
                try {
                    using(var stream=new FileStream(StateFile("activity.log"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        bool truncated=stream.Length>64000;
                        if(truncated)stream.Seek(-64000,SeekOrigin.End);
                        using(var reader=new StreamReader(stream,Encoding.UTF8)) {
                            if(truncated)reader.ReadLine();
                            content=String.Join(Environment.NewLine,reader.ReadToEnd().Split('\n')
                                .Where(line=>!line.Contains("  Observed rates:")).Select(line=>line.TrimEnd('\r')));
                        }
                    }
                } catch(FileNotFoundException){content="No automation activity recorded yet.";}
                catch(IOException){content="Activity log is temporarily unavailable.";}
                catch(UnauthorizedAccessException){content="Windows could not read the activity log.";}
                if(content==log.Text)return;
                int selection=log.SelectionStart;
                log.Text=content;
                if(!follow.Checked){log.SelectionStart=Math.Min(selection,log.TextLength);return;}
                log.SelectionStart=log.TextLength;log.ScrollToCaret();
            };
            refresh.Click+=(o,e)=>read();
            copy.Click+=(o,e)=>{
                try {if(log.TextLength>0)Clipboard.SetText(log.Text);}
                catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(dialog,"Clipboard is busy. Try again.","Copy log");}
            };
            dialog.Controls.Add(log);dialog.Controls.Add(toolbar);
            using(var updates=new System.Windows.Forms.Timer {Interval=1500}) {
                updates.Tick+=(o,e)=>{if(follow.Checked)read();};
                follow.CheckedChanged+=(o,e)=>{if(follow.Checked){read();log.SelectionStart=log.TextLength;log.ScrollToCaret();}};
                read();updates.Start();dialog.ShowDialog(this);
            }
        }
    }
    internal void SendCommand(string command){
        if(!liveControl || (command!="PAUSE" && command!="RESUME" && command!="RETRY_STOP" && command!="OFFLINE" &&
            !command.StartsWith("APPROVE_SALE=",StringComparison.Ordinal) && !command.StartsWith("SKIP_SALE=",StringComparison.Ordinal) &&
            !command.StartsWith("FOCUS=",StringComparison.Ordinal))) return;
        try {
            if(!File.Exists(GamePaths.LiveFile) || DateTime.UtcNow-File.GetLastWriteTimeUtc(GamePaths.LiveFile)>=TimeSpan.FromSeconds(10)) {RefreshData();return;}
            string directory=StateFile("commands");
            Directory.CreateDirectory(directory);
            lastCommandTicks=Math.Max(DateTime.UtcNow.Ticks,lastCommandTicks+1);
            string id=lastCommandTicks.ToString("D19",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N");
            string tmp=Path.Combine(directory,id+".tmp");
            try {
                File.WriteAllText(tmp,connectionId+"\n"+command,new UTF8Encoding(false));
                File.Move(tmp,Path.Combine(directory,id+".cmd"));
            } finally { if(File.Exists(tmp))File.Delete(tmp); }
            pendingCommands[id]=command;
            connection.Text="Command queued";
        }catch(Exception e){MessageBox.Show(this,e.Message,"Melvor Pilot");}
    }
    static void PublishTemp(string tmp,string dest){
        // The game may consume control.txt between Exists and Replace.
        if(File.Exists(dest)){
            try {File.Replace(tmp,dest,null);return;}
            catch(FileNotFoundException){if(!File.Exists(tmp))throw;}
        }
        File.Move(tmp,dest);
    }
    static bool GameRunning(){
        var processes=Process.GetProcessesByName("Melvor2");
        try{return processes.Length>0;}finally{foreach(var process in processes)process.Dispose();}
    }
    internal static bool InstallMod(string gameFolder,byte[] mod,bool running){
        string dest=Path.Combine(gameFolder,"mods","SkillAdvisor","SkillAdvisor.dll");
        if(File.Exists(dest) && new FileInfo(dest).Length==mod.Length && File.ReadAllBytes(dest).SequenceEqual(mod)) return true;
        if(running) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        string tmp=dest+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,mod);PublishTemp(tmp,dest);return true;}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static void LaunchSteam() {
        Process.Start(new ProcessStartInfo("steam://rungameid/3218350"){UseShellExecute=true});
    }
    static bool OptionEnabled(string file) {
        return TryReadSetting(file)=="1";
    }
    static bool HasLoader(string folder) {
        return File.Exists(Path.Combine(folder,"override.cfg")) &&
            File.Exists(Path.Combine(folder,"data_MelvorModLoader_windows_x86_64","MelvorModLoader.dll"));
    }
    static string SavedGameFolder() {
        try {
            string folder=ReadSetting("game-folder.txt");
            return folder.Length!=0 && File.Exists(Path.Combine(folder,"Melvor2.exe")) ? folder : null;
        } catch(IOException) { return null; }
        catch(UnauthorizedAccessException) { return null; }
    }
    string ChooseGameFolder() {
        using(var picker=new OpenFileDialog { Filter="Melvor Idle 2|Melvor2.exe",FileName="Melvor2.exe",
                   Title="Locate Melvor2.exe",InitialDirectory=game??"" }) {
            if(picker.ShowDialog(this)!=DialogResult.OK) return null;
            if(!String.Equals(Path.GetFileName(picker.FileName),"Melvor2.exe",StringComparison.OrdinalIgnoreCase)) {
                MessageBox.Show(this,"Select Melvor2.exe in the Melvor Idle 2 game folder.","Game folder");
                return null;
            }
            return Path.GetDirectoryName(picker.FileName);
        }
    }
    internal void StartMelvor() {
        if(updating) return;
        if(pilotSession!=null || DateTime.UtcNow<launchUntil) return;
        try {
            if(gameRunning()) {
                if(canStartBot) {
                    pilotSession=new PilotSession(StateFile(PilotSession.FileName),OptionEnabled("start-paused.txt"));
                    hadGame=true;
                    startupMessage=null;
                }
                return;
            }
            if(game==null) {
                string selected=ChooseGameFolder();
                if(selected!=null) { WriteSetting("game-folder.txt",selected);game=selected;startupMessage=null; }
                return;
            }
            if(!File.Exists(Path.Combine(game,"Melvor2.exe"))) {
                game=null;startupMessage="The saved game folder is unavailable. Choose it again.";
                return;
            }
            if(!HasLoader(game)) {
                startupMessage="Install Melvor Mod Loader in the selected game folder, then press Start Melvor again.";
                return;
            }
            byte[] binary;
            using(var bridge=Assembly.GetExecutingAssembly().GetManifestResourceStream("SkillAdvisor.dll"))
            using(var buffer=new MemoryStream()) {
                if(bridge==null)throw new InvalidDataException("The automation component is missing.");
                bridge.CopyTo(buffer);
                binary=buffer.ToArray();
            }
            if(!InstallMod(game,binary,gameRunning())) {
                startupMessage="Close Melvor before updating the automation mod.";
                return;
            }
            if(gameRunning()) return;
            pilotSession=new PilotSession(StateFile(PilotSession.FileName),OptionEnabled("start-paused.txt"),true);
            launchGame();
            launchUntil=DateTime.UtcNow.AddSeconds(15);
            startupMessage=null;
        } catch(Exception error) {
            EndPilotSession();
            startupMessage="Could not start the bot. "+error.Message;
        }
        finally { RefreshData(); }
    }

    void EndPilotSession() {
        if(pilotSession==null) return;
        pilotSession.Dispose();
        pilotSession=null;
        hadGame=false;
        liveControl=false;
        connectionId="";pendingCommands.Clear();
    }
}
internal static class Entry{
    [STAThread]static int Main(string[] args){
        if(args.Length>0 && args[0]=="--apply-pilot-update") return PilotUpdates.Apply(args);
        if(args.Length>0 && args[0]=="--check"){
            try{
                string game=GamePaths.Installs().FirstOrDefault();string file=args.Length>2?args[2]:GamePaths.Saves().FirstOrDefault();
                if(game==null||file==null)throw new IOException("Game or character unavailable.");
                Snapshot s=Snapshot.Load(file,game);
                string report=String.Format("{0} | {1} skills | {2} stacks | Total {3} | GP {4} | Normal Logs {5} | Catalog {6}\r\n",s.Character,s.XP.Count,s.Items.Count,s.TotalLevel,s.Gold,s.Items.ContainsKey("NormalLog")?s.Items["NormalLog"]:0,Recipe.All.Length)+Planner.Advice(s,"All skills");
                if(args.Length>1)File.WriteAllText(args[1],report);else Console.WriteLine(report);
                return 0;
            }catch(Exception e){if(args.Length>1)File.WriteAllText(args[1],e.ToString());return 1;}
        }
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new AdvisorForm()){
            form.Shown+=(o,e)=>{
                if(args.Length==2 && args[0]=="--pilot-update-ready") PilotUpdates.SignalReady(args[1]);
                else if(args.Length==0 || args[0]!="--pilot-update-rollback") form.CheckPilotUpdates(false);
            };
            Application.Run(form);
        }
        return 0;
    }
}

