using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class AdvisorForm
{
    sealed class GoalType
    {
        internal readonly string Id;
        internal GoalType(string id){Id=id;}
        public override string ToString(){
            switch(Id) {
                case "Item stock":return "Stockpile";
                case "Skill level":return "Reach a level";
                case "Gather more":return "Gather more";
                case "Action count":return "Run an activity";
                case "Upgrade materials":return "Gather upgrade materials";
                case "Purchase":return "Buy an upgrade";
                default:return Id;
            }
        }
    }

    string ReadQueueCode(Form parent,GoalTarget[] catalog)
    {
        using(var dialog=QueueDialog("Import queue code",530)) {
            var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(10),FlowDirection=FlowDirection.TopDown,WrapContents=false};
            var input=new TextBox {Width=485,MaxLength=180000,AccessibleName="Queue share code",BackColor=Surface,ForeColor=Ink};
            string result=null;
            panel.Controls.Add(new Label{Text="Paste a Melvor Pilot queue code to preview its goals.",AutoSize=true});
            panel.Controls.Add(input);
            panel.Controls.Add(WorkspaceButton("Preview import",()=>{
                string draft=GoalWorkspace.DecodeShareCode(input.Text.Trim());
                var goals=draft==null?new List<GoalWorkspace.Entry>():GoalWorkspace.Parse(draft);
                if(goals.Count==0){MessageBox.Show(dialog,"This code has no valid goals.","Import queue code");return;}
                var behavior=GoalWorkspace.ReadSettings(draft);
                string preview=String.Join(Environment.NewLine,goals.Take(8).Select(e=>DescribeGoal(e,catalog)))+
                    (goals.Count>8?"\n... and "+(goals.Count-8)+" more":"");
                preview+="\n\nSettings used when importing into an empty queue"+
                    "\nMode: "+(GoalWorkspace.QueueOnly(draft)?"Queue only":"Flexible")+
                    "\nWhen blocked: "+behavior.WhenBlocked+"\nAfter the queue: "+behavior.End+
                    "\nRepeat: "+(behavior.Repeat?"Yes":"No")+
                    (behavior.Start.Length>0?"\nStarts at: "+(goals.FindIndex(e=>e.Id==behavior.Start)+1):"")+
                    (behavior.Fallback.Length>0?"\nFallback goal: "+(goals.FindIndex(e=>e.Id==behavior.Fallback)+1):"")+
                    (behavior.Stop.Length>0?"\nStop: "+behavior.Stop+" "+behavior.StopTarget+" "+behavior.StopAmount:"");
                if(MessageBox.Show(dialog,"Add "+goals.Count+" goals to the draft?\n\n"+preview,"Queue import preview",
                    MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                result=draft;
                dialog.DialogResult=DialogResult.OK;
            }));
            dialog.Controls.Add(panel);
            return dialog.ShowDialog(parent)==DialogResult.OK?result:null;
        }
    }

    sealed class NamedQueue
    {
        internal readonly string Id,Name,Content;
        internal NamedQueue(string id,string name,string content){Id=id;Name=name;Content=content;}
        public override string ToString(){return Name;}
    }

    NamedQueue[] NamedQueues()
    {
        string sample=ProfileFile("named-queue-");
        string folder=Path.GetDirectoryName(StateFile(sample));
        if(!Directory.Exists(folder))return new NamedQueue[0];
        try {
            return Directory.GetFiles(folder,sample+"*.txt").Take(100).Select(path=>{
                string filename=Path.GetFileNameWithoutExtension(path);
                string id=filename.Substring(sample.Length);
                if(!GoalWorkspace.IsId(id) || new FileInfo(path).Length>128*1024)return null;
                string document=File.ReadAllText(path);
                int split=document.IndexOf('\n');
                return split<=0?null:new NamedQueue(id,document.Substring(0,split).Trim(),document.Substring(split+1));
            }).Where(x=>x!=null).OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        } catch(IOException){return new NamedQueue[0];} catch(UnauthorizedAccessException){return new NamedQueue[0];}
    }

    Form QueueDialog(string title,int width)
    {
        return new Form {Text=title,ClientSize=new Size(width,330),StartPosition=FormStartPosition.CenterParent,
            BackColor=Base,ForeColor=Ink,Font=Font,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false};
    }

    void SaveNamedQueue(Form parent,IEnumerable<GoalWorkspace.Entry> entries,bool only,GoalWorkspace.Settings settings)
    {
        var list=entries.ToList();
        if(list.Count==0)return;
        using(var dialog=QueueDialog("Save named queue",410)) {
            dialog.ClientSize=new Size(410,110);
            var prompt=new TextBox {Width=355,MaxLength=60,BackColor=Surface,ForeColor=Ink,AccessibleName="Queue name"};
            var save=WorkspaceButton("Save named queue",()=>{
                string name=prompt.Text.Trim();
                if(name.Length==0 || name.Any(char.IsControl))return;
                var prior=NamedQueues().FirstOrDefault(q=>String.Equals(q.Name,name,StringComparison.CurrentCultureIgnoreCase));
                if(prior!=null && MessageBox.Show(dialog,"Replace '"+name+"'?","Save named queue",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                string id=prior==null?Guid.NewGuid().ToString("N"):prior.Id;
                try {
                    WriteSetting(ProfileFile(GoalWorkspace.NamedFile(id)),name+"\n"+GoalWorkspace.Serialize(list,only,settings));
                    dialog.DialogResult=DialogResult.OK;
                } catch(IOException error){MessageBox.Show(dialog,error.Message,"Save named queue");}
                catch(UnauthorizedAccessException error){MessageBox.Show(dialog,error.Message,"Save named queue");}
            });
            var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12),FlowDirection=FlowDirection.TopDown};
            panel.Controls.Add(prompt);panel.Controls.Add(save);dialog.Controls.Add(panel);dialog.AcceptButton=save;
            dialog.ShowDialog(parent);
        }
    }

    NamedQueue ChooseNamedQueue(Form parent)
    {
        var queues=NamedQueues();
        if(queues.Length==0){MessageBox.Show(parent,"Save a named queue first.","Load named queue");return null;}
        using(var dialog=QueueDialog("Load named queue",400)) {
            var list=new ListBox {Dock=DockStyle.Fill,BackColor=Surface,ForeColor=Ink};
            list.Items.AddRange(queues);list.SelectedIndex=0;
            var open=WorkspaceButton("Load into editor",()=>dialog.DialogResult=DialogResult.OK);
            open.Dock=DockStyle.Bottom;dialog.AcceptButton=open;
            dialog.Controls.Add(list);dialog.Controls.Add(open);
            return dialog.ShowDialog(parent)==DialogResult.OK?list.SelectedItem as NamedQueue:null;
        }
    }

    sealed class QueueRuleControls
    {
        internal PilotSelect Kind;
        internal PilotSearch Target;
        internal NumericUpDown Amount;
        internal string KindValue {get{return Convert.ToString(Kind.SelectedItem);}}
        internal string TargetId {get{var selected=Target.SelectedItem as GoalTarget;return selected==null?"":selected.Id;}}
        internal bool Valid {get{return KindValue=="" || (KindValue=="Minutes" || TargetId!="") &&
            (Amount.Value>0 || KindValue=="Stock remaining");}}
    }

    QueueRuleControls AddQueueRule(FlowLayoutPanel panel,string title,string[] kinds,
        string initialKind,string initialTarget,int initialAmount,GoalTarget[] catalog)
    {
        panel.Controls.Add(new Label {Text=title,AutoSize=true,ForeColor=Ink,Margin=new Padding(3,10,3,2)});
        var row=new FlowLayoutPanel {AutoSize=true,WrapContents=false};
        var captions=kinds.Select((kind,i)=>i==0?"No rule":kind).ToArray();
        var rule=new QueueRuleControls {
            Kind=new PilotSelect(captions) {Width=150,AccessibleName=title},
            Target=TargetPicker(title+" target"),
            Amount=new NumericUpDown {Width=75,Maximum=Int32.MaxValue,Value=initialAmount,BackColor=Surface,ForeColor=Ink,
                AccessibleName=title+" amount"}
        };
        Action filter=()=>{
            int index=rule.Kind.SelectedIndex;
            string selected=index<=0?"":kinds[index];
            string category=selected=="Skill level"?"Skill":"Item";
            var candidates=catalog.Where(c=>c.Kind==category).ToList();
            if(selected==initialKind && initialTarget!="" && candidates.All(c=>c.Id!=initialTarget))
                candidates.Add(new GoalTarget{Kind=category,Id=initialTarget,Name=initialTarget,Details=""});
            rule.Target.SetItems(candidates);
            rule.Target.Visible=index>0 && selected!="Minutes";
            rule.Amount.Visible=index>0;
        };
        rule.Kind.SelectedIndexChanged+=(o,e)=>filter();
        rule.Kind.SelectedIndex=Math.Max(0,Array.IndexOf(kinds,initialKind));
        filter();
        rule.Target.SelectedItem=rule.Target.Items.Cast<GoalTarget>().FirstOrDefault(t=>t.Id==initialTarget);
        row.Controls.Add(rule.Kind);row.Controls.Add(rule.Target);row.Controls.Add(rule.Amount);
        panel.Controls.Add(row);
        return rule;
    }

    bool ChooseGoalRules(Form parent,GoalTarget[] catalog,GoalWorkspace.Entry entry)
    {
        using(var dialog=QueueDialog("Goal rules",525)) {
            var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(10),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
            var condition=AddQueueRule(panel,"Only run when",GoalWorkspace.ConditionKinds,entry.Condition,entry.ConditionTarget,entry.ConditionAmount,catalog);
            var skip=new PilotCheck {Text="Skip this pass when the rule is false",Checked=entry.SkipIfFalse,AutoSize=true};
            panel.Controls.Add(skip);
            panel.Controls.Add(new Label {Text="Otherwise Pilot waits in Queue only and checks again.",AutoSize=true,ForeColor=Secondary});
            var stop=AddQueueRule(panel,"Finish early when",GoalWorkspace.StopKinds,entry.Stop,entry.StopTarget,entry.StopAmount,catalog);
            panel.Controls.Add(WorkspaceButton("Apply rules",()=>{
                if(!condition.Valid || !stop.Valid){MessageBox.Show(dialog,"Choose a target and enter a valid limit.","Goal rules");return;}
                entry.Condition=GoalWorkspace.ConditionKinds[condition.Kind.SelectedIndex];
                entry.ConditionTarget=condition.TargetId;entry.ConditionAmount=(int)condition.Amount.Value;entry.SkipIfFalse=skip.Checked;
                entry.Stop=GoalWorkspace.StopKinds[stop.Kind.SelectedIndex];
                entry.StopTarget=stop.TargetId;entry.StopAmount=(int)stop.Amount.Value;
                dialog.DialogResult=DialogResult.OK;
            }));
            dialog.Controls.Add(panel);
            return dialog.ShowDialog(parent)==DialogResult.OK;
        }
    }

    bool ChooseQueueSettings(Form parent,GoalTarget[] catalog,IEnumerable<GoalWorkspace.Entry> entries,GoalWorkspace.Settings settings)
    {
        using(var dialog=QueueDialog("Queue behavior",555)) {
            dialog.ClientSize=new Size(555,405);
            var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(10),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
            var mode=new PilotSelect(GoalWorkspace.FinishModes) {Width=175,AccessibleName="When queue ends"};
            var waiting=new PilotSelect(GoalWorkspace.FinishModes) {Width=175,AccessibleName="When queue is blocked"};
            waiting.SelectedItem=settings.WhenBlocked;
            mode.SelectedItem=settings.End;
            var fallback=new PilotSelect(new object[]{"Choose fallback"}.Concat(entries.Where(e=>e.Kind=="Item stock" || e.Kind=="Gather more" || e.Kind=="Skill level" || e.Kind=="Action count").Select(e=>(object)new GoalTarget{
                Id=e.Id,Name=DescribeGoal(e,catalog)})).ToArray()) {Width=300,AccessibleName="Fallback goal"};
            fallback.SelectedItem=fallback.Items.OfType<GoalTarget>().FirstOrDefault(x=>x.Id==settings.Fallback)??fallback.Items[0];
            var next=new PilotSelect(new object[]{"No next queue"}.Concat(NamedQueues().Cast<object>()).ToArray()) {Width=300,AccessibleName="Next named queue"};
            next.SelectedItem=next.Items.OfType<NamedQueue>().FirstOrDefault(x=>x.Id==settings.Next)??next.Items[0];
            var repeat=new PilotCheck {Text="Repeat while each pass makes progress",Checked=settings.Repeat,AutoSize=true};
            Func<bool> needsFallback=()=>Equals(mode.SelectedItem,"Fallback goal") || Equals(waiting.SelectedItem,"Fallback goal");
            mode.SelectedIndexChanged+=(o,e)=>fallback.Enabled=needsFallback();
            waiting.SelectedIndexChanged+=(o,e)=>fallback.Enabled=needsFallback();
            fallback.Enabled=needsFallback();
            repeat.CheckedChanged+=(o,e)=>next.Enabled=!repeat.Checked;
            next.Enabled=!repeat.Checked;
            panel.Controls.Add(new Label{Text="After the queue",AutoSize=true});
            panel.Controls.Add(mode);
            panel.Controls.Add(new Label{Text="While a goal is blocked",AutoSize=true});
            panel.Controls.Add(waiting);panel.Controls.Add(fallback);panel.Controls.Add(repeat);panel.Controls.Add(next);
            var stop=AddQueueRule(panel,"Stop the whole queue when",GoalWorkspace.StopKinds,settings.Stop,settings.StopTarget,settings.StopAmount,catalog);
            panel.Controls.Add(WorkspaceButton("Apply behavior",()=>{
                var selectedFallback=fallback.SelectedItem as GoalTarget;
                if(!stop.Valid || needsFallback() && selectedFallback==null) {
                    MessageBox.Show(dialog,"Choose the fallback and any required stop target.","Queue behavior");return;
                }
                settings.End=(string)mode.SelectedItem;settings.WhenBlocked=(string)waiting.SelectedItem;
                settings.Fallback=needsFallback()?selectedFallback.Id:"";
                var selectedNext=next.SelectedItem as NamedQueue;
                settings.Repeat=repeat.Checked;settings.Next=repeat.Checked || selectedNext==null?"":selectedNext.Id;
                settings.Stop=GoalWorkspace.StopKinds[stop.Kind.SelectedIndex];
                settings.StopTarget=stop.TargetId;settings.StopAmount=(int)stop.Amount.Value;
                dialog.DialogResult=DialogResult.OK;
            }));
            dialog.Controls.Add(panel);
            return dialog.ShowDialog(parent)==DialogResult.OK;
        }
    }

    static string DescribeGoal(GoalWorkspace.Entry entry,GoalTarget[] catalog)
    {
        var target=catalog.FirstOrDefault(c=>c.Id==entry.Target && c.Kind!="Action" || c.Id==entry.Target && entry.Kind=="Action count");
        var named=new GoalWorkspace.Entry(entry.Id,entry.Kind,target==null?entry.Target:target.Name,entry.Quantity);
        var activity=catalog.FirstOrDefault(c=>c.Kind=="Action" && c.Id==entry.Activity);
        named.Activity=activity==null?entry.Activity:activity.Name;
        return named.ToString();
    }
}
