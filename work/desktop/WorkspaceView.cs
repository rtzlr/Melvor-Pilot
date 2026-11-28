using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

internal sealed class PilotSearch : PilotButton {
    readonly string placeholder;
    readonly Func<object,string> searchKey;
    readonly ToolStripDropDown popup;
    readonly ToolStripControlHost host;
    readonly Panel panel,searchRow;
    readonly TextBox query;
    readonly ListBox results;
    readonly Label empty;
    object selectedItem;
    internal event EventHandler SelectedIndexChanged;
    protected override bool HasMenu { get {return true;} }

    internal PilotSearch(string placeholder,Func<object,string> searchKey) {
        this.placeholder=placeholder;
        this.searchKey=searchKey;
        PilotPalette.StyleDropdown(this);
        Text=placeholder;
        Items=new object[0];
        popup=new ToolStripDropDown {BackColor=PilotPalette.Border,ForeColor=PilotPalette.Ink,Padding=new Padding(1),
            RenderMode=ToolStripRenderMode.System};
        panel=new Panel {BackColor=PilotPalette.Surface,Padding=new Padding(7)};
        searchRow=new Panel {Dock=DockStyle.Top,BackColor=PilotPalette.Base,Padding=new Padding(8,5,8,5)};
        query=new TextBox {Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,BackColor=PilotPalette.Base,
            ForeColor=PilotPalette.Ink,AccessibleName="Search by name or ID"};
        searchRow.Controls.Add(query);
        results=new ListBox {Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,DrawMode=DrawMode.OwnerDrawFixed,
            BackColor=PilotPalette.Surface,ForeColor=PilotPalette.Ink,IntegralHeight=false,AccessibleName="Search results"};
        empty=new Label {Text="No matching results",Dock=DockStyle.Fill,Padding=new Padding(6),
            ForeColor=PilotPalette.Muted,BackColor=PilotPalette.Surface};
        panel.Controls.Add(empty);
        panel.Controls.Add(results);
        panel.Controls.Add(searchRow);
        host=new ToolStripControlHost(panel) {AutoSize=false,Margin=Padding.Empty};
        popup.Items.Add(host);
        query.TextChanged+=(o,e)=>Filter();
        PreviewKeyDownEventHandler searchKeys=(o,e)=>{
            if(e.KeyCode==Keys.Up || e.KeyCode==Keys.Down || e.KeyCode==Keys.Enter || e.KeyCode==Keys.Escape)e.IsInputKey=true;
        };
        query.PreviewKeyDown+=searchKeys;
        results.PreviewKeyDown+=searchKeys;
        query.KeyDown+=(o,e)=>HandleSearchKey(e);
        results.KeyDown+=(o,e)=>HandleSearchKey(e);
        results.MouseClick+=(o,e)=>{
            int index=results.IndexFromPoint(e.Location);
            if(e.Button==MouseButtons.Left && index>=0)Choose(index);
        };
        results.DrawItem+=(o,e)=>{
            if(e.Index<0)return;
            Color fill=(e.State&DrawItemState.Selected)!=0?PilotPalette.Active:PilotPalette.Surface;
            using(var brush=new SolidBrush(fill))e.Graphics.FillRectangle(brush,e.Bounds);
            var label=new Rectangle(e.Bounds.X+7,e.Bounds.Y,e.Bounds.Width-14,e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics,results.Items[e.Index].ToString(),results.Font,label,PilotPalette.Ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
            if(results.Focused)e.DrawFocusRectangle();
        };
        popup.Opened+=(o,e)=>query.Focus();
    }
    internal object[] Items {get;private set;}
    internal object SelectedItem {
        get {return selectedItem;}
        set {
            if(value!=null && Array.IndexOf(Items,value)<0)return;
            if(Equals(value,selectedItem))return;
            selectedItem=value;
            Text=value==null?placeholder:value.ToString();
            var changed=SelectedIndexChanged;
            if(changed!=null)changed(this,EventArgs.Empty);
        }
    }
    internal void SetItems(IEnumerable<object> entries) {
        Items=entries.ToArray();
        if(popup.Visible)popup.Close();
        SelectedItem=null;
    }
    protected override void OnClick(EventArgs e) {
        base.OnClick(e);
        if(IsDisposed || popup.IsDisposed || popup.Visible)return;
        panel.Font=Font;
        results.ItemHeight=Math.Max(23,Font.Height+11);
        searchRow.Height=query.PreferredHeight+13;
        host.Size=new Size(Math.Max(Width,Font.Height*17),results.ItemHeight*7+searchRow.Height+panel.Padding.Vertical);
        query.Text="";
        Filter();
        popup.Show(this,new Point(0,Height+4),ToolStripDropDownDirection.BelowRight);
    }
    void Filter() {
        string term=query.Text.Trim();
        var matches=Items.Where(item=>item.ToString().IndexOf(term,StringComparison.CurrentCultureIgnoreCase)>=0 ||
            searchKey(item).IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)
            .OrderByDescending(item=>String.Equals(item.ToString(),term,StringComparison.CurrentCultureIgnoreCase) ||
                String.Equals(searchKey(item),term,StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item=>item.ToString().StartsWith(term,StringComparison.CurrentCultureIgnoreCase)).ToArray();
        results.BeginUpdate();
        results.Items.Clear();
        results.Items.AddRange(matches);
        if(matches.Length>0)results.SelectedIndex=term.Length==0 && selectedItem!=null?Math.Max(0,Array.IndexOf(matches,selectedItem)):0;
        results.EndUpdate();
        empty.Visible=matches.Length==0;
        results.Visible=matches.Length>0;
    }
    void HandleSearchKey(KeyEventArgs e) {
        switch(e.KeyCode){
            case Keys.Up:
            case Keys.Down:
                if(results.Items.Count>0)results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,
                    results.SelectedIndex+(e.KeyCode==Keys.Up?-1:1)));
                break;
            case Keys.Enter:
                if(results.SelectedIndex>=0)Choose(results.SelectedIndex);
                break;
            case Keys.Escape:
                popup.Close();
                Focus();
                break;
            default: return;
        }
        e.SuppressKeyPress=true;
    }
    void Choose(int index) {
        SelectedItem=results.Items[index];
        popup.Close();
        Focus();
    }
    protected override void Dispose(bool disposing) {
        if(disposing && popup!=null)popup.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed partial class AdvisorForm
{
    sealed class GoalTarget
    {
        internal string Kind,Id,Name,Details;
        public override string ToString(){return Name;}
    }
    GoalTarget[] GoalCatalog()
    {
        string source=TryReadSetting(ProfileFile("goal-catalog.tsv"));
        if(source.Length==0) {
            var stream=typeof(AdvisorForm).Assembly.GetManifestResourceStream("goal-catalog.tsv");
            if(stream==null) return new GoalTarget[0];
            using(var reader=new StreamReader(stream)) source=reader.ReadToEnd();
        }
        return source.Split('\n').Select(line=>line.TrimEnd('\r').Split('\t')).Where(r=>r.Length==4)
            .Select(r=>new GoalTarget{Kind=r[0],Id=r[1],Name=r[2],Details=r[3]}).OrderBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    PilotSearch TargetPicker(string label)
    {
        return new PilotSearch(label=="Find bank item"?"Search bank items...":"Search goal targets...",
            item=>((GoalTarget)item).Id) {Width=248,AccessibleName=label};
    }
    string ProfileCaption(bool compact=false)
    {
        string name=Get(workspaceState,"Character");
        return name.Length>0?"Character: "+name:compact?"Default profile":"Default profile for characters without saved preferences";
    }

    void ReviewSale()
    {
        string sale=Get(workspaceState,"Sale"),token=Get(workspaceState,"SaleToken"),connection=connectionId;
        if(!liveControl || token.Length==0)return;
        if(MessageBox.Show(this,sale,"Review bank sale",MessageBoxButtons.OKCancel)==DialogResult.OK &&
            connection==connectionId && token==Get(workspaceState,"SaleToken")) SendCommand("APPROVE_SALE="+token);
    }
    Dictionary<string,string> workspaceState=new Dictionary<string,string>(StringComparer.Ordinal);
    string ProfileFile(string name)
    {
        string id=Get(workspaceState,"SaveId");
        return GoalWorkspace.FileFor(name,id.Length>0?id:TryReadSetting("save-id.txt"));
    }

    static AutomationOptions ReadProfileOptions(string file,long floor)
    {
        if(!File.Exists(StateFile(file))) file=AutomationOptions.FileName;
        return AutomationOptions.Parse(TryReadSetting(file),floor);
    }

    PilotButton WorkspaceButton(string name,Action click)
    {
        var button=new PilotButton {Text=name,AutoSize=true};
        StyleButton(button);
        button.Click+=(sender,args)=>click();
        return button;
    }

    void ShowWorkspace()
    {
        string queueFile=ProfileFile(GoalWorkspace.QueueFile);
        string progressFile=ProfileFile(GoalWorkspace.ProgressFile);

        using(var dialog=new Form {Text="Goals and decisions",StartPosition=FormStartPosition.CenterParent,
            BackColor=Base,ForeColor=Ink,Font=Font,Icon=Icon,Size=new Size(825,660),MinimumSize=new Size(580,540),AutoScaleMode=AutoScaleMode.Dpi}) {
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(16)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,44));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,56));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var title=new Label {Text="Goal queue   |   "+ProfileCaption(),AutoSize=true,ForeColor=Ink,Font=new Font(Font.FontFamily,12,FontStyle.Bold)};
            root.Controls.Add(title,0,0);
            string savedQueue=TryReadSetting(File.Exists(StateFile(queueFile))?queueFile:GoalWorkspace.QueueFile);
            var exclusive=new PilotCheck {Text="Queue only (run goals in order)",Checked=GoalWorkspace.QueueOnly(savedQueue),
                AutoSize=true,ForeColor=Ink,Margin=new Padding(3,3,3,8)};
            root.Controls.Add(exclusive,0,1);
            var list=new ListBox {Dock=DockStyle.Fill,BackColor=Surface,ForeColor=Ink,IntegralHeight=false,AccessibleName="Goal queue"};
            root.Controls.Add(list,0,2);
            var edits=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};
            var kind=new PilotSelect(GoalWorkspace.Kinds) {Width=146,AccessibleName="Goal type"};
            kind.SelectedIndex=0;
            var catalog=GoalCatalog();
            var target=TargetPicker("Goal name or ID");
            var amount=new NumericUpDown {Minimum=1,Maximum=Int32.MaxValue,Width=97,BackColor=Surface,ForeColor=Ink,AccessibleName="Target quantity"};
            var requirements=new Label {AutoSize=true,ForeColor=Secondary,MaximumSize=new Size(730,0)};
            Action filter=()=>{
                string selected=(string)kind.SelectedItem;
                string category=selected=="Purchase"?"Purchase":selected=="Quest preparation"?"Quest":
                    selected=="Skill level" || selected.StartsWith("Guild ",StringComparison.Ordinal)?"Skill":"Item";
                target.SetItems(catalog.Where(c=>c.Kind==category));
                amount.Enabled=category!="Purchase" && category!="Quest";
                requirements.Text="Search by name or ID and select a "+category.ToLowerInvariant()+".";
            };
            kind.SelectedIndexChanged+=(sender,args)=>filter();
            target.SelectedIndexChanged+=(sender,args)=>{
                var selected=target.SelectedItem as GoalTarget;
                requirements.Text=selected!=null && selected.Details.Length>0?selected.Details:"Select a target to see its known requirements.";
            };
            filter();
            var entries=GoalWorkspace.Parse(savedQueue);
            var save=WorkspaceButton("Save queue",()=>{});
            save.Enabled=false;
            exclusive.CheckedChanged+=(sender,args)=>save.Enabled=true;
            string oldRows="";
            Action<int> populate=index=>{
                var done=new HashSet<string>(TryReadSetting(progressFile).Split('\n').Select(s=>s.Trim()),StringComparer.Ordinal);
                var statuses=Get(workspaceState,"QueueRows").Split('\u001e').Select(r=>r.Split('\u001f'))
                    .Where(r=>r.Length==3).GroupBy(r=>r[0]).ToDictionary(g=>g.Key,g=>g.Last());
                list.BeginUpdate();
                list.Items.Clear();
                foreach(var entry in entries) {
                    string[] status;
                    string state=done.Contains(entry.Id)?"Done":statuses.TryGetValue(entry.Id,out status)?status[1]:"Queued";
                    var known=catalog.FirstOrDefault(c=>c.Id==entry.Target);
                    var label=known==null?entry:new GoalWorkspace.Entry(entry.Id,entry.Kind,known.Name,entry.Quantity);
                    list.Items.Add(state+"  |  "+label);
                }
                if(index>=0 && index<entries.Count) list.SelectedIndex=index;
                list.EndUpdate();
            };
            Action<int> move=direction=>{
                int from=list.SelectedIndex,to=from+direction;
                if(from<0 || to<0 || to>=entries.Count)return;
                var item=entries[from];entries.RemoveAt(from);entries.Insert(to,item);
                save.Enabled=true;populate(to);
            };
            edits.Controls.Add(kind);edits.Controls.Add(target);edits.Controls.Add(amount);
            var addGoal=WorkspaceButton("Add goal",()=>{
                var selected=target.SelectedItem as GoalTarget;
                if(selected==null || entries.Count>=100) {
                    requirements.Text=entries.Count>=100?"The queue is full.":"Choose a matching target from the list.";
                    return;
                }
                entries.Add(new GoalWorkspace.Entry(Guid.NewGuid().ToString("N"),(string)kind.SelectedItem,selected.Id,(int)amount.Value));
                save.Enabled=true;populate(entries.Count-1);target.SelectedItem=null;
            });
            edits.Controls.Add(addGoal);
            edits.Controls.Add(WorkspaceButton("Move up",()=>move(-1)));
            edits.Controls.Add(WorkspaceButton("Move down",()=>move(1)));
            edits.Controls.Add(WorkspaceButton("Remove",()=>{
                int i=list.SelectedIndex;if(i<0)return;
                entries.RemoveAt(i);save.Enabled=true;populate(Math.Min(i,entries.Count-1));
            }));
            save.Click+=(sender,args)=>{
                try {WriteSetting(queueFile,GoalWorkspace.Serialize(entries,exclusive.Checked));save.Enabled=false;}
                catch(IOException error){MessageBox.Show(dialog,error.Message,"Save goal queue");}
                catch(UnauthorizedAccessException error){MessageBox.Show(dialog,error.Message,"Save goal queue");}
            };
            edits.Controls.Add(save);root.Controls.Add(edits,0,3);
            root.Controls.Add(requirements,0,4);
            var decisions=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Surface,
                ForeColor=Ink,AccessibleName="Current decision and forecasts"};
            root.Controls.Add(decisions,0,5);
            var controls=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};
            var offline=WorkspaceButton("Prepare offline",()=>SendCommand("OFFLINE"));
            controls.Controls.Add(offline);
            root.Controls.Add(controls,0,6);dialog.Controls.Add(root);
            dialog.FormClosing+=(sender,args)=>{
                if(save.Enabled && MessageBox.Show(dialog,"Discard unsaved changes to the goal queue?","Unsaved goals",
                    MessageBoxButtons.OKCancel)!=DialogResult.OK)args.Cancel=true;
            };
            populate(0);
            string progress=TryReadSetting(progressFile);
            Action update=()=>{
                bool same=queueFile==ProfileFile(GoalWorkspace.QueueFile);
                string latest=TryReadSetting(progressFile);
                string rows=Get(workspaceState,"QueueRows");
                if(latest!=progress || rows!=oldRows) {progress=latest;oldRows=rows;populate(list.SelectedIndex);}
                var data=same?workspaceState:new Dictionary<string,string>();
                offline.Enabled=same && liveControl && Get(data,"State")!="Dry run" && Get(data,"QueueOnly")!="1";
                string[] fields={"Queue","Decision","Forecast","Reservations","Offline","Retry","Ack"};
                string view=String.Join("\r\n\r\n",fields.Where(k=>Get(data,k).Length>0).Select(k=>
                    k+"\r\n"+Get(data,k).Replace("\t","\r\n")));
                if(!same)view="The connected character changed. Reopen this window for its goal queue.";
                else if(view.Length==0)view="Start Pilot to see the current plan, sale requests, and passive deliveries.";
                if(decisions.Text!=view)decisions.Text=view;
            };
            using(var clock=new Timer {Interval=1000}) {
                clock.Tick+=(sender,args)=>update();update();clock.Start();dialog.ShowDialog(this);
            }
        }
    }

    void ShowItemRules(Form owner,AutomationOptions preferences)
    {
        using(var dialog=new Form {Text="Item protection and reserves",StartPosition=FormStartPosition.CenterParent,
            Size=new Size(690,480),MinimumSize=new Size(520,400),AutoScaleMode=AutoScaleMode.Dpi,BackColor=Base,ForeColor=Ink,Font=Font}) {
            var rules=new Dictionary<string,int>(preferences.ItemRules,StringComparer.OrdinalIgnoreCase);
            var known=GoalCatalog().Where(c=>c.Kind=="Item").ToArray();
            var list=new ListView {Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,MultiSelect=false,
                BackColor=Surface,ForeColor=Ink,AccessibleName="Item rules"};
            list.Columns.Add("Item",285);list.Columns.Add("Rule",225);
            var picker=TargetPicker("Find bank item");
            picker.SetItems(known);
            var mode=new PilotSelect("Keep quantity","Never sell","Never consume") {Width=145,AccessibleName="Protection rule"};
            var amount=new NumericUpDown {Maximum=1000000,Width=85,AccessibleName="Quantity to keep",BackColor=Surface,ForeColor=Ink};
            mode.SelectedIndex=0;mode.SelectedIndexChanged+=(o,e)=>amount.Enabled=mode.SelectedIndex==0;
            Action refresh=()=>{
                list.Items.Clear();
                foreach(var entry in rules.OrderBy(p=>p.Key)) {
                    var item=known.FirstOrDefault(c=>c.Id==entry.Key);
                    var row=new ListViewItem(item==null?entry.Key:item.Name) {Tag=entry.Key};
                    row.SubItems.Add(entry.Value==-2?"Never consume or sell":entry.Value==-1?"Never sell":"Keep "+entry.Value.ToString("N0"));
                    list.Items.Add(row);
                }
            };
            var edits=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true};
            edits.Controls.Add(picker);edits.Controls.Add(mode);edits.Controls.Add(amount);
            edits.Controls.Add(WorkspaceButton("Set rule",()=>{
                var item=picker.SelectedItem as GoalTarget;
                if(item==null){MessageBox.Show(dialog,"Choose an item from the search results.","Find item");return;}
                rules[item.Id]=mode.SelectedIndex==0?(int)amount.Value:-mode.SelectedIndex;refresh();
            }));
            edits.Controls.Add(WorkspaceButton("Remove rule",()=>{
                if(list.SelectedItems.Count==0)return;
                rules.Remove((string)list.SelectedItems[0].Tag);refresh();
            }));
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
            buttons.Controls.Add(WorkspaceButton("Apply item rules",()=>{
                preferences.ItemRules.Clear();
                foreach(var pair in rules)preferences.ItemRules.Add(pair.Key,pair.Value);
                dialog.DialogResult=DialogResult.OK;
            }));
            dialog.Controls.Add(list);dialog.Controls.Add(edits);dialog.Controls.Add(buttons);
            refresh();dialog.ShowDialog(owner);
        }
    }

    void CopyDiagnostics()
    {
        string[] keys={"State","Focus","QueueOnly","Activity","Lane","Purpose","Next","Decision","Forecast","Retry","Warning","Reservations","QueueRows"};
        string report="Melvor Pilot "+PilotSession.Build+"\r\n"+String.Join("\r\n",keys.Select(k=>k+"  "+Get(workspaceState,k)
            .Replace('\u001e','\n').Replace('\u001f',' ').Replace("\t"," | ")));
        try {Clipboard.SetText(report);}
        catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(this,"Clipboard is busy.","Copy diagnostics");}
    }


    bool TransferPreferences(Form owner,string file,bool import)
    {
        using(FileDialog picker=import?(FileDialog)new OpenFileDialog():new SaveFileDialog()) {
            picker.Filter="Pilot preferences (*.txt)|*.txt";
            if(!import)picker.FileName="Melvor Pilot preferences.txt";
            if(picker.ShowDialog(owner)!=DialogResult.OK)return false;
            try {
                if(import) {
                    if(new FileInfo(picker.FileName).Length>262144)throw new IOException("The preferences file is too large.");
                    string content=File.ReadAllText(picker.FileName);
                    if(!content.StartsWith("Priority=",StringComparison.Ordinal) || !content.Contains("\nCraftBatch="))
                        throw new IOException("Choose a preferences file exported by Melvor Pilot.");
                    if(MessageBox.Show(owner,"Replace the preferences for this profile?","Import preferences",MessageBoxButtons.OKCancel)!=DialogResult.OK)return false;
                    WriteSetting(file,AutomationOptions.Parse(content,0).Serialize());
                } else File.WriteAllText(picker.FileName,ReadProfileOptions(file,0).Serialize(),new UTF8Encoding(false));
            } catch(Exception error){MessageBox.Show(owner,error.Message,"Transfer preferences");return false;}
            return true;
        }
    }
}
