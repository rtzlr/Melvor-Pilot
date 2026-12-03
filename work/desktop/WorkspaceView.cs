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
        public override string ToString(){
            if(Kind=="Action" && Details!=null) {
                string skill=Details.Split('|')[0].Trim();
                return skill+" | "+Name+(Details.Contains("| Locked")?" (locked)":"");
            }
            if((Kind=="Skill" || Kind=="Guild skill") && !String.IsNullOrEmpty(Details))
                return Name+" | "+Details.Split('|')[0].Trim()+(Details.Contains("| Locked")?" (locked)":"");
            return Name;
        }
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

        using(var actionsMenu=new PilotMenu())
        using(var rowMenu=new PilotMenu())
        using(var dialog=new Form {Text="Action queue",StartPosition=FormStartPosition.CenterParent,
            BackColor=Base,ForeColor=Ink,Font=Font,Icon=Icon,Size=new Size(825,660),MinimumSize=new Size(580,540),AutoScaleMode=AutoScaleMode.Dpi}) {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(16)};
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var title=new Label {Text=ProfileCaption(),AutoSize=true,ForeColor=Ink,Font=new Font(Font.FontFamily,12,FontStyle.Bold),Margin=new Padding(3,0,3,10)};
            layout.Controls.Add(title,0,0);
            var tabs=new PilotTabs {AccessibleName="Action queue views"};
            var queuePage=tabs.AddPage("Queue");
            var planPage=tabs.AddPage("Live plan");
            var previewPage=tabs.AddPage("Plan preview");
            layout.Controls.Add(tabs,0,1);
            dialog.Controls.Add(layout);
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=7,Padding=new Padding(12)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            for(int row=0;row<5;row++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            queuePage.Controls.Add(root);
            string queueAtOpen=TryReadSetting(File.Exists(StateFile(queueFile))?queueFile:GoalWorkspace.QueueFile);
            string savedQueue=queueAtOpen;
            var exclusive=new PilotCheck {Text="Queue only (run goals in order)",Checked=GoalWorkspace.QueueOnly(savedQueue),
                AutoSize=true,ForeColor=Ink,Margin=new Padding(3,3,3,8)};
            root.Controls.Add(exclusive,0,0);
            var list=new ListBox {Dock=DockStyle.Fill,BackColor=Surface,ForeColor=Ink,IntegralHeight=false,AccessibleName="Goal queue"};
            root.Controls.Add(list,0,1);
            var edits=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};
            var kind=new PilotSelect(GoalWorkspace.Kinds.Select(k=>(object)new GoalType(k)).ToArray())
                {Width=160,AccessibleName="Goal type"};
            Func<string> goalKind=()=>((GoalType)kind.SelectedItem).Id;
            Action<string> selectKind=id=>kind.SelectedItem=kind.Items.Cast<GoalType>().FirstOrDefault(option=>option.Id==id);
            kind.SelectedIndex=0;
            var catalog=GoalCatalog();
            var target=TargetPicker("Goal name or ID");
            var activity=new PilotSearch("Any suitable activity",item=>((GoalTarget)item).Id)
                {Width=240,AccessibleName="Exact activity"};
            var optionsRow=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,Margin=Padding.Empty};
            var current=WorkspaceButton("Use current activity",()=>{});
            var rules=WorkspaceButton("Goal rules",()=>{});
            optionsRow.Controls.AddRange(new Control[]{activity,current,rules});
            var draftRules=new GoalWorkspace.Entry("","","",1);
            var settings=GoalWorkspace.ReadSettings(savedQueue);
            string previewId="";
            var preview=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                BackColor=Surface,ForeColor=Ink,AccessibleName="Draft queue preview"};
            previewPage.Padding=new Padding(12);previewPage.Controls.Add(preview);
            preview.Text="Select Preview plan in the Queue tab to model the draft against the connected character.";
            var amount=new NumericUpDown {Minimum=1,Maximum=Int32.MaxValue,Width=97,BackColor=Surface,ForeColor=Ink,AccessibleName="Target quantity"};
            var requirements=new Label {AutoSize=true,ForeColor=Secondary};
            root.ClientSizeChanged+=(o,e)=>requirements.MaximumSize=new Size(Math.Max(100,root.ClientSize.Width-root.Padding.Horizontal-6),0);
            GoalTarget editingTarget=null;
            Action filter=()=>{
                string selected=goalKind();
                string category=selected=="Purchase"?"Purchase":selected=="Action count"?"Action":selected=="Upgrade materials"?"Upgrade group":selected=="Quest preparation"?"Quest":
                    selected=="Skill level"?"Skill":selected.StartsWith("Guild ",StringComparison.Ordinal)?"Guild skill":"Item";
                bool legacyGuild=category=="Guild skill" && !catalog.Any(c=>c.Kind=="Guild skill");
                var options=catalog.Where(c=>c.Kind==category || legacyGuild && c.Kind=="Skill" ||
                    selected=="Upgrade materials" && (c.Kind=="Purchase" || c.Kind=="Upgrade group"));
                if(editingTarget!=null && selected==editingTarget.Kind && !options.Any(c=>c.Id==editingTarget.Id))
                    options=options.Concat(new[]{editingTarget});
                target.SetItems(options);
                amount.Visible=amount.Enabled=category!="Purchase" && category!="Quest" && category!="Upgrade group" && selected!="Recipe unlock";
                activity.Visible=selected=="Skill level";
                requirements.Text="Search by name or ID and select a "+category.ToLowerInvariant()+".";
            };
            kind.SelectedIndexChanged+=(sender,args)=>filter();
            Action describe=()=>{
                var selected=target.SelectedItem as GoalTarget;
                if(selected==null){requirements.Text="Select a target to see its known requirements.";return;}
                var pinned=activity.SelectedItem as GoalTarget;
                var text=new GoalWorkspace.Entry("",goalKind(),selected.Name,(int)amount.Value);
                text.Activity=pinned==null?"":pinned.Name;
                requirements.Text=text+(selected.Details.Length>0?" | "+selected.Details:"");
            };
            target.SelectedIndexChanged+=(sender,args)=>{
                var selected=target.SelectedItem as GoalTarget;
                activity.SetItems(catalog.Where(c=>c.Kind=="Action" && selected!=null &&
                    c.Id.StartsWith(selected.Id+"|",StringComparison.Ordinal)));
                describe();
            };
            amount.ValueChanged+=(o,e)=>describe();
            activity.SelectedIndexChanged+=(o,e)=>describe();
            current.Click+=(o,e)=>{
                string id=Get(workspaceState,"ActivitySource");
                string name=Get(workspaceState,"Activity");
                string skill=Get(workspaceState,"ActivitySkill");
                var matched=catalog.Where(c=>c.Kind=="Action" && (skill.Length==0 ||
                    c.Id.StartsWith("MelvorBase:"+skill+"|",StringComparison.Ordinal))).Where(c=>
                    id.Length>0 && c.Id.EndsWith("|"+id,StringComparison.Ordinal) || c.Name==name).ToArray();
                if(matched.Length!=1){requirements.Text="No unique supported activity matches what Melvor is running.";return;}
                selectKind("Action count");
                target.SelectedItem=matched[0];
            };
            rules.Click+=(o,e)=>ChooseGoalRules(dialog,catalog,draftRules);
            filter();
            var entries=GoalWorkspace.Parse(savedQueue);
            var save=WorkspaceButton("Save queue",()=>{});
            save.Enabled=false;
            exclusive.CheckedChanged+=(sender,args)=>save.Enabled=true;
            string oldRows="",oldActive="";
            Action<int> populate=index=>{
                var done=new HashSet<string>(TryReadSetting(progressFile).Split('\n').Select(s=>s.Trim()),StringComparer.Ordinal);
                var statuses=Get(workspaceState,"QueueRows").Split('\u001e').Select(r=>r.Split('\u001f'))
                    .Where(r=>r.Length==3).GroupBy(r=>r[0]).ToDictionary(g=>g.Key,g=>g.Last());
                list.BeginUpdate();
                list.Items.Clear();
                foreach(var entry in entries) {
                    string[] status;
                    string state=done.Contains(entry.Id)?"Done":statuses.TryGetValue(entry.Id,out status)?status[1]:"Queued";
                    if(!done.Contains(entry.Id) && entry.Id==Get(workspaceState,"QueueActiveId"))state="Running";
                    else if(entry.Id==settings.Fallback && !done.Contains(entry.Id))state="Fallback";
                    string[] detail;
                    string why=statuses.TryGetValue(entry.Id,out detail)?detail[2]:"";
                    if(state=="Running" && why.Length==0)why=Get(workspaceState,"Activity");
                    list.Items.Add(state+"  |  "+DescribeGoal(entry,catalog)+(why.Length>0?"  |  "+why:""));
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
            string editingId=null;
            var addGoal=new PilotButton {Text="Add goal",AutoSize=true};
            StyleButton(addGoal);
            var cancelEdit=new PilotButton {Text="Cancel edit",AutoSize=true,Visible=false};
            StyleButton(cancelEdit);
            Action resetEditor=()=>{
                editingId=null;
                editingTarget=null;
                draftRules=new GoalWorkspace.Entry("","","",1);
                addGoal.Text="Add goal";
                StyleButton(addGoal);
                StyleButton(save,true);
                cancelEdit.Visible=false;
                filter();
                amount.Value=1;
            };
            cancelEdit.Click+=(o,e)=>resetEditor();
            Func<string,GoalWorkspace.Entry> formEntry=id=>{
                var selected=target.SelectedItem as GoalTarget;
                var pinned=activity.SelectedItem as GoalTarget;
                if(selected==null)return null;
                return new GoalWorkspace.Entry(id,goalKind(),selected.Id,amount.Enabled?(int)amount.Value:1) {
                    Activity=activity.Visible && pinned!=null?pinned.Id:"",
                    Condition=draftRules.Condition,ConditionTarget=draftRules.ConditionTarget,ConditionAmount=draftRules.ConditionAmount,
                    SkipIfFalse=draftRules.SkipIfFalse,Stop=draftRules.Stop,StopTarget=draftRules.StopTarget,StopAmount=draftRules.StopAmount
                };
            };
            addGoal.Click+=(o,e)=>{
                var candidate=formEntry(editingId??Guid.NewGuid().ToString("N"));
                if(candidate==null || editingId==null && entries.Count>=GoalWorkspace.MaxEntries) {
                    requirements.Text=candidate==null?"Choose a matching target from the list.":"The queue is full.";
                    return;
                }
                int index=editingId==null?-1:entries.FindIndex(entry=>entry.Id==editingId);
                if(index>=0) {
                    var existing=entries[index];
                    if(GoalWorkspace.SerializeEntry(existing)!=GoalWorkspace.SerializeEntry(candidate)) {
                        var replacement=candidate.Copy(Guid.NewGuid().ToString("N"));
                        entries[index]=replacement;
                        if(settings.Start==existing.Id)settings.Start=replacement.Id;
                        if(settings.Fallback==existing.Id)settings.Fallback=replacement.Id;
                        save.Enabled=true;
                    }
                } else {
                    entries.Add(candidate);
                    index=entries.Count-1;
                    save.Enabled=true;
                }
                resetEditor();
                populate(index);
            };
            edits.Controls.Add(addGoal);
            edits.Controls.Add(cancelEdit);
            Action editSelected=()=>{
                int index=list.SelectedIndex;
                if(index<0 || editingId!=null)return;
                var entry=entries[index];
                editingId=entry.Id;
                draftRules=entry.Copy(entry.Id);
                editingTarget=new GoalTarget {Kind=entry.Kind,Id=entry.Target,Name=entry.Target,Details=""};
                selectKind(entry.Kind);
                filter();
                target.SelectedItem=target.Items.Cast<GoalTarget>().FirstOrDefault(c=>c.Id==entry.Target);
                activity.SelectedItem=activity.Items.Cast<GoalTarget>().FirstOrDefault(c=>c.Id==entry.Activity);
                amount.Value=entry.Quantity;
                addGoal.Text="Apply goal edit";
                StyleButton(addGoal,true);
                StyleButton(save);
                cancelEdit.Visible=true;
                if(amount.Enabled) amount.Focus();
                else target.Focus();
            };
            Action removeSelected=()=>{
                int index=list.SelectedIndex;
                if(index<0 || editingId!=null)return;
                entries.RemoveAt(index);save.Enabled=true;populate(entries.Count==0?-1:Math.Min(index,entries.Count-1));
            };
            Action clearCompleted=()=>{
                if(editingId!=null)return;
                var completed=new HashSet<string>(TryReadSetting(progressFile).Split('\n').Select(id=>id.Trim()),StringComparer.Ordinal);
                if(entries.RemoveAll(entry=>completed.Contains(entry.Id))==0)return;
                save.Enabled=true;populate(Math.Min(list.SelectedIndex,entries.Count-1));
            };
            var rowActions=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,Margin=Padding.Empty};
            var edit=WorkspaceButton("Edit",editSelected);
            var remove=WorkspaceButton("Remove",removeSelected);
            var up=WorkspaceButton("Move up",()=>move(-1));
            var down=WorkspaceButton("Move down",()=>move(1));
            var clear=WorkspaceButton("Clear completed",clearCompleted);
            rowActions.Controls.AddRange(new Control[]{edit,remove,up,down,clear});
            Action syncRowActions=()=>{
                int index=list.SelectedIndex;
                edit.Enabled=remove.Enabled=editingId==null && index>=0;
                up.Enabled=index>0;
                down.Enabled=index>=0 && index<entries.Count-1;
                clear.Enabled=editingId==null && list.Items.Cast<string>().Any(row=>row.StartsWith("Done  |",StringComparison.Ordinal));
            };
            list.SelectedIndexChanged+=(o,e)=>syncRowActions();
            cancelEdit.Click+=(o,e)=>syncRowActions();
            edit.Click+=(o,e)=>syncRowActions();
            list.MouseDoubleClick+=(o,e)=>{
                if(list.IndexFromPoint(e.Location)>=0) {editSelected();syncRowActions();}
            };
            list.KeyDown+=(o,e)=>{
                if(e.KeyCode==Keys.Delete && remove.Enabled)removeSelected();
                else if(e.KeyCode==Keys.F2 && edit.Enabled)editSelected();
                else return;
                e.SuppressKeyPress=true;
                syncRowActions();
            };
            var editedMenu=rowMenu.Items.Add("Edit selected goal",null,(o,e)=>edit.PerformClick());
            var removeMenu=rowMenu.Items.Add("Remove selected goal",null,(o,e)=>remove.PerformClick());
            list.ContextMenuStrip=rowMenu;
            list.MouseDown+=(o,e)=>{
                if(e.Button==MouseButtons.Right) list.SelectedIndex=list.IndexFromPoint(e.Location);
            };
            rowMenu.Opening+=(o,e)=>{
                editedMenu.Enabled=edit.Enabled;
                removeMenu.Enabled=remove.Enabled;
                e.Cancel=!edit.Enabled && !remove.Enabled;
            };
            actionsMenu.Items.Add("Queue behavior",null,(o,e)=>{
                if(ChooseQueueSettings(dialog,catalog,entries,settings)){save.Enabled=true;populate(list.SelectedIndex);}
            });
            actionsMenu.Items.Add("Run from selected goal",null,(o,e)=>{
                if(list.SelectedIndex<0 || editingId!=null || !liveControl)return;
                string completed=TryReadSetting(progressFile);
                var entry=entries[list.SelectedIndex];
                if(entry.Id==settings.Fallback || completed.Split('\n').Any(id=>id.Trim()==entry.Id)){
                    requirements.Text="Choose an unfinished goal outside the fallback.";
                    return;
                }
                settings.Start=entry.Id;
                settings.Run=Guid.NewGuid().ToString("N");
                exclusive.Checked=true;
                save.Enabled=true;
                save.PerformClick();
                if(!save.Enabled && automationState=="Paused")SendCommand("RESUME");
            });
            actionsMenu.Items.Add("Reset starting point",null,(o,e)=>{settings.Start="";save.Enabled=true;});
            actionsMenu.Items.Add("Save named queue",null,(o,e)=>SaveNamedQueue(dialog,entries,exclusive.Checked,settings));
            actionsMenu.Items.Add("Load named queue",null,(o,e)=>{
                if(editingId!=null || save.Enabled && MessageBox.Show(dialog,"Replace the current unsaved draft?",
                    "Load named queue",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                var stored=ChooseNamedQueue(dialog);
                if(stored==null)return;
                settings=GoalWorkspace.ReadSettings(stored.Content);
                settings.Origin=stored.Id;
                settings.Run=Guid.NewGuid().ToString("N");
                entries=GoalWorkspace.CopyQueue(GoalWorkspace.Parse(stored.Content),settings);
                exclusive.Checked=GoalWorkspace.QueueOnly(stored.Content);
                save.Enabled=true;populate(0);
            });
            actionsMenu.Items.Add("Copy queue code",null,(o,e)=>{
                if(entries.Count==0)return;
                try {Clipboard.SetText(GoalWorkspace.ShareCode(entries,exclusive.Checked,settings));requirements.Text="Queue code copied.";}
                catch(System.Runtime.InteropServices.ExternalException){requirements.Text="The clipboard is busy. Try again.";}
            });
            actionsMenu.Items.Add("Import queue code",null,(o,e)=>{
                var imported=ReadQueueCode(dialog,catalog);
                if(imported==null)return;
                var importedEntries=GoalWorkspace.Parse(imported);
                if(entries.Count+importedEntries.Count>GoalWorkspace.MaxEntries){
                    requirements.Text="This code has too many goals to append.";return;
                }
                if(entries.Count==0) {
                    settings=GoalWorkspace.ReadSettings(imported);
                    settings.Next="";
                    exclusive.Checked=GoalWorkspace.QueueOnly(imported);
                    importedEntries=GoalWorkspace.CopyQueue(importedEntries,settings);
                } else importedEntries=GoalWorkspace.CopyTemplate(importedEntries);
                entries.AddRange(importedEntries);save.Enabled=true;populate(entries.Count-importedEntries.Count);
            });
            actionsMenu.Items.Add("Save queue as template",null,(o,e)=>SaveQueueTemplate(dialog,entries));
            actionsMenu.Items.Add("Add goals from template",null,(o,e)=>{
                var loaded=ReadQueueTemplate(dialog,entries.Count,id=>{
                    var item=catalog.FirstOrDefault(candidate=>candidate.Id==id);
                    return item==null?id:item.Name;
                });
                if(loaded.Count==0)return;
                entries.AddRange(loaded);save.Enabled=true;populate(entries.Count-loaded.Count);
            });
            actionsMenu.Items.Add(new ToolStripSeparator());
            var offline=actionsMenu.Items.Add("Prepare offline",null,(o,e)=>SendCommand("OFFLINE"));
            var queueActions=new PilotButton {Text="Queue actions",AutoSize=true,ContextMenuStrip=actionsMenu};
            StyleButton(queueActions);
            queueActions.Click+=(o,e)=>actionsMenu.Open(queueActions,ToolStripDropDownDirection.AboveRight);
            save.Click+=(sender,args)=>{
                if(editingId!=null) {
                    requirements.Text="Apply or cancel the goal edit before saving the queue.";
                    return;
                }
                if(queueFile!=ProfileFile(GoalWorkspace.QueueFile)) {
                    MessageBox.Show(dialog,"The character changed. Reopen Action queue to edit the current queue.","Save goal queue");
                    return;
                }
                try {
                    if(!entries.Any(e=>e.Id==settings.Start))settings.Start="";
                    if(!entries.Any(e=>e.Id==settings.Fallback)) {
                        settings.Fallback="";
                        if(settings.End=="Fallback goal")settings.End="Idle";
                        if(settings.WhenBlocked=="Fallback goal")settings.WhenBlocked="Idle";
                    }
                    string currentQueue=TryReadSetting(File.Exists(StateFile(queueFile))?queueFile:GoalWorkspace.QueueFile);
                    if(currentQueue!=queueAtOpen) {
                        requirements.Text="The active queue changed. Reopen Action queue before saving to this character.";
                        return;
                    }
                    string nextQueue=GoalWorkspace.Serialize(entries,exclusive.Checked,settings);
                    WriteSetting(queueFile,nextQueue);
                    queueAtOpen=nextQueue.Trim();
                    save.Enabled=false;
                }
                catch(IOException error){MessageBox.Show(dialog,error.Message,"Save goal queue");}
                catch(UnauthorizedAccessException error){MessageBox.Show(dialog,error.Message,"Save goal queue");}
            };
            root.Controls.Add(rowActions,0,2);
            root.Controls.Add(edits,0,3);
            root.Controls.Add(optionsRow,0,4);
            root.Controls.Add(requirements,0,5);
            var controls=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft};
            StyleButton(save,true);
            controls.Controls.Add(save);
            controls.Controls.Add(queueActions);
            controls.Controls.Add(WorkspaceButton("Preview plan",()=>{
                if(queueFile!=ProfileFile(GoalWorkspace.QueueFile) || Get(workspaceState,"Character").Length==0) {
                    preview.Text="Connect the character to preview current inventory and unlocks.";
                } else {
                    var draft=entries.ToList();
                    var candidate=formEntry(editingId??Guid.NewGuid().ToString("N"));
                    if(candidate!=null) {
                        int index=draft.FindIndex(e=>e.Id==candidate.Id);
                        if(index>=0)draft[index]=candidate.Copy(Guid.NewGuid().ToString("N"));
                        else if(draft.Count<GoalWorkspace.MaxEntries)draft.Add(candidate);
                    }
                    previewId=Guid.NewGuid().ToString("N");
                    try {
                        WriteSetting(ProfileFile(GoalWorkspace.PreviewRequest),previewId+"\n"+GoalWorkspace.Serialize(draft,exclusive.Checked,settings));
                        preview.Text="Modeling the draft against the current character...";
                    } catch(IOException error){preview.Text=error.Message;} catch(UnauthorizedAccessException error){preview.Text=error.Message;}
                }
                tabs.SelectedIndex=2;
            }));
            root.Controls.Add(controls,0,6);
            var decisions=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Surface,
                ForeColor=Ink,AccessibleName="Current decision and forecasts"};
            planPage.Padding=new Padding(12);
            planPage.Controls.Add(decisions);
            dialog.FormClosing+=(sender,args)=>{
                if((save.Enabled || editingId!=null) && MessageBox.Show(dialog,"Discard unsaved changes to the goal queue?","Unsaved goals",
                    MessageBoxButtons.OKCancel)!=DialogResult.OK)args.Cancel=true;
            };
            populate(0);
            syncRowActions();
            string progress=TryReadSetting(progressFile);
            Action update=()=>{
                bool same=queueFile==ProfileFile(GoalWorkspace.QueueFile);
                string latest=TryReadSetting(progressFile);
                string rows=Get(workspaceState,"QueueRows");
                string activeId=Get(workspaceState,"QueueActiveId");
                if(latest!=progress || rows!=oldRows || activeId!=oldActive) {
                    progress=latest;oldRows=rows;oldActive=activeId;populate(list.SelectedIndex);syncRowActions();
                }
                var data=same?workspaceState:new Dictionary<string,string>();
                if(same && previewId.Length>0) {
                    string result=TryReadSetting(ProfileFile(GoalWorkspace.PreviewResult));
                    if(result.StartsWith(previewId+"\n",StringComparison.Ordinal)) {
                        preview.Text=result.Substring(previewId.Length+1).Replace("\n","\r\n");previewId="";
                    }
                }
                offline.Enabled=same && liveControl && Get(data,"State")!="Dry run" && Get(data,"QueueOnly")!="1";
                var sections=new[]{
                    new[]{ "Mode", "EffectiveMode" }, new[]{ "Current goal", "Queue" }, new[]{ "Waiting on", "Blocker" }, new[]{ "What to do next", "BlockerAction" },
                    new[]{ "Route comparison", "Decision" }, new[]{ "Passive skills", "Passive" }, new[]{ "Expected deliveries", "Forecast" },
                    new[]{ "Reserved items", "Reservations" }, new[]{ "Offline", "Offline" }, new[]{ "Retries", "Retry" },
            new[]{ "Replanning", "Review" },
                    new[]{ "Game acknowledgement", "Ack" }
                };
                string view=String.Join("\r\n\r\n",sections.Where(section=>Get(data,section[1]).Length>0).Select(section=>
                    section[0]+"\r\n"+Get(data,section[1]).Replace("\t","\r\n")));
                if(!same)view="The connected character changed. Reopen this window for its goal queue.";
                else if(view.Length==0)view="Start Pilot to see the current plan, sale requests, and passive deliveries.";
                if(decisions.Text!=view)decisions.Text=view;
            };
            using(var clock=new Timer {Interval=1000}) {
                clock.Tick+=(sender,args)=>update();update();clock.Start();dialog.ShowDialog(this);
            }
        }
    }

    static void SaveQueueTemplate(Form owner,List<GoalWorkspace.Entry> entries)
    {
        if(entries.Count==0) {
            MessageBox.Show(owner,"Add a goal to the queue first.","Save queue template");
            return;
        }
        using(var dialog=new SaveFileDialog {Filter="Melvor Pilot queue template (*.txt)|*.txt",FileName="Goal queue.txt"}) {
            if(dialog.ShowDialog(owner)!=DialogResult.OK)return;
            try { File.WriteAllText(dialog.FileName,GoalWorkspace.Serialize(entries),new UTF8Encoding(false)); }
            catch(IOException error) { MessageBox.Show(owner,error.Message,"Save queue template"); }
            catch(UnauthorizedAccessException error) { MessageBox.Show(owner,error.Message,"Save queue template"); }
        }
    }

    static List<GoalWorkspace.Entry> ReadQueueTemplate(Form owner,int existing,Func<string,string> displayName)
    {
        using(var dialog=new OpenFileDialog {Filter="Melvor Pilot queue template (*.txt)|*.txt"}) {
            if(dialog.ShowDialog(owner)!=DialogResult.OK)return new List<GoalWorkspace.Entry>();
            try {
                if(new FileInfo(dialog.FileName).Length>128*1024) throw new IOException("The template is too large.");
                var template=GoalWorkspace.Parse(File.ReadAllText(dialog.FileName));
                if(template.Count==0) throw new IOException("The template contains no valid goals.");
                if(template.Count+existing>GoalWorkspace.MaxEntries) throw new IOException("This template will not fit in the queue.");
                var preview=template.Take(8).Select(entry=>
                    new GoalWorkspace.Entry(entry.Id,entry.Kind,displayName(entry.Target),entry.Quantity).ToString());
                string summary=string.Join(Environment.NewLine,preview)+(template.Count>8?"\n… and "+(template.Count-8)+" more":"");
                if(MessageBox.Show(owner,"Add "+template.Count+" goals to the end of the queue?\n\n"+summary,"Queue template",
                    MessageBoxButtons.OKCancel)==DialogResult.OK)
                    return GoalWorkspace.CopyTemplate(template);
            }
            catch(IOException error) { MessageBox.Show(owner,error.Message,"Read queue template"); }
            catch(UnauthorizedAccessException error) { MessageBox.Show(owner,error.Message,"Read queue template"); }
            return new List<GoalWorkspace.Entry>();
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
        string[] keys={"State","Focus","QueueOnly","EffectiveMode","Review","Activity","Lane","Purpose","Next","Blocker","BlockerAction","Decision","Passive","Forecast","Retry","Warning","Reservations","QueueRows"};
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
