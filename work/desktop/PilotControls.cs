using System;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;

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
