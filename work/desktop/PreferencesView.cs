using System;
using System.Drawing;
using System.Globalization;
using System.Collections.Generic;
using System.Windows.Forms;

internal sealed partial class AdvisorForm
{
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
                flag("Run queued goals before automatic progression",config.QueueFirst,v=>config.QueueFirst=v);
                section("Active planning");
                flag("Buy and prepare skill upgrades",config.Tools,v=>config.Tools=v);
                flag("Take Astrology detours when they pay off",config.Astrology,v=>config.Astrology=v);
                tab("Passive");
                section("Background upkeep");
                flag("Tend passive skills while another skill is focused",config.TendPassiveSkillsDuringFocus,v=>config.TendPassiveSkillsDuringFocus=v);
                section("Farming");
                flag("Maintain Farming plots and crops",config.Farming,v=>config.Farming=v);
                flag("Build and upgrade Farming plots",config.FarmingUpgrades,v=>config.FarmingUpgrades=v);
                section("Ranching");
                flag("Maintain Ranching animals and enclosures",config.Ranching,v=>config.Ranching=v);
                flag("Build and upgrade Ranching facilities",config.RanchingUpgrades,v=>config.RanchingUpgrades=v);
                var buyAnimals=flag("Buy Ranching animals automatically",config.BuyRanchAnimals,v=>config.BuyRanchAnimals=v);
                buyAnimals.Margin=new Padding(20,4,3,4);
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
                tab("Advanced");
                section("Tools and offline play");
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
                section("Fishing and crafting");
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
}
