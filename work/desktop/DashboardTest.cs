using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
internal static class DashboardTest {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
 [STAThread] static void Main(string[] args){
    if(args.Length>0 && args[0]=="--apply-pilot-update"){
        Environment.ExitCode=PilotUpdates.Apply(args,Console.Error.WriteLine);return;
    }
    if(args.Length==2 && args[1]=="--updater-test"){UpdateTest.Run(args[0]);return;}
    Application.EnableVisualStyles();
    string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N").Substring(0,12));
    Directory.CreateDirectory(root);
    string temp=Path.Combine(root,"live.txt");
    var one=new byte[]{1,2};var two=new byte[]{3,4};
    Verify(AdvisorForm.InstallMod(root,one,false),"install");
    Verify(AdvisorForm.InstallMod(root,one,true),"already installed");
    Verify(!AdvisorForm.InstallMod(root,two,true),"running update deferred");
    Verify(AdvisorForm.InstallMod(root,two,false),"update");
    typeof(GamePaths).GetField("LiveFile",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,temp);
    var game=Path.Combine(root,"game");
    Directory.CreateDirectory(game);
    File.WriteAllText(Path.Combine(game,"Melvor2.exe"),"fixture");
    File.WriteAllText(Path.Combine(root,"game-folder.txt"),game);
    File.WriteAllText(Path.Combine(root,"reduce-motion.txt"),"1");
    bool running=false;
    int launches=0;
    long clock=1324000;
    using(var f=new AdvisorForm(()=>running,()=>launches++,()=>clock)) {
      Func<string,Label> label=n=>(Label)typeof(AdvisorForm).GetField(n,Flags).GetValue(f);
      var values=(Dictionary<string,Label>)typeof(AdvisorForm).GetField("values",Flags).GetValue(f);
      f.ShowInTaskbar=false;f.Opacity=0;f.Show();Application.DoEvents();
      try{
        var launch=(Button)typeof(AdvisorForm).GetField("launch",Flags).GetValue(f);
        var rune=(ActivityRune)typeof(AdvisorForm).GetField("rune",Flags).GetValue(f);
        var mod=Path.Combine(game,"mods","SkillAdvisor","SkillAdvisor.dll");
        Verify(label("connection").Text=="Ready"&&launch.Visible&&launch.Enabled&&launches==0&&!File.Exists(mod),"dashboard opens without launching or installing");
        Verify(!rune.MotionEnabled,"reduced motion loads from settings");
        f.StartMelvor();
        Verify(launches==0&&!File.Exists(mod)&&label("hint").Text.Contains("Mod Loader"),"launch reports missing loader");
        var loader=Path.Combine(game,"data_MelvorModLoader_windows_x86_64");
        Directory.CreateDirectory(loader);
        File.WriteAllText(Path.Combine(loader,"MelvorModLoader.dll"),"fixture");
        File.WriteAllText(Path.Combine(game,"override.cfg"),"fixture");
        File.WriteAllText(Path.Combine(root,"start-paused.txt"),"1");
        typeof(AdvisorForm).GetField("startupMessage",Flags).SetValue(f,null);
        f.RefreshData();Application.DoEvents();
        using(var image=new System.Drawing.Bitmap(f.Width,f.Height)) {
            f.DrawToBitmap(image,new System.Drawing.Rectangle(0,0,image.Width,image.Height));
            image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DashboardReadyPreview.png"));
        }
        f.StartMelvor();
        string sessionPath=Path.Combine(root,PilotSession.FileName);
        bool startsPaused,launchedGame;
        string sessionId=PilotSession.Read(sessionPath,out startsPaused,out launchedGame);
        Verify(launches==1&&File.Exists(mod)&&!launch.Enabled&&sessionId.Length>0&&startsPaused&&launchedGame,
            "explicit start updates mod and honors start paused option");
        f.StartMelvor();
        Verify(launches==1,"double launch suppressed");
        running=true;
        File.WriteAllText(temp,"old advisor text");f.RefreshData();
        Verify(label("connection").Text=="Mod update needed","old");
        File.WriteAllText(temp,PilotSession.Protocol+"\nState=Ready");f.RefreshData();
        Verify(label("connection").Text=="Mod update needed","older mod with the same protocol is detected");
        File.WriteAllText(temp,PilotSession.SnapshotHeader.Replace(PilotSession.PairId,Guid.NewGuid().ToString("N"))+"State=Ready");f.RefreshData();
        Verify(label("connection").Text=="Mod update needed","another build with the same release number is detected");
        string snapshot=PilotSession.SnapshotHeader+"PilotSession="+sessionId+"\n";
        File.WriteAllText(temp,snapshot+"State=Connecting\nActivity=Pinned character not found.");f.RefreshData();
        Verify(label("hint").Text.Contains("Pinned character not found")&&!launch.Visible,"pinned save status");
        File.WriteAllText(temp,snapshot+"Character=Test\nConnectionId=mock-game\nState=Running\nActivity=Mining Copper Ore\nPurpose=Smithing 9\nNext=Smelt Copper Bars\nETA=2 min\nProgress=8 / 10\nFocus=Mining\nXP=120\nGoals=2\nGold=8,513\nUptime=22m\nSessionStartedTick=1000\nPercent=80\nHealth=98 / 100 HP | 12 meals\nBank=127 / 130 slots used\nRates=500 XP/h | 40 net GP/h\nTools=Copper Pickaxe Head needs 12 Copper Bars\nUpgrade=Bought Copper Pickaxe Head");f.RefreshData();
        Verify(label("activity").Text=="Mining Copper Ore"&&label("nowNext").Text.Contains("Smelt Copper Bars")&&values["Progress"].Visible&&!values["Passive"].Visible,"live");
        var metrics=(Dictionary<string,Label>)typeof(AdvisorForm).GetField("metricsValues",Flags).GetValue(f);
        var focus=(PilotSelect)typeof(AdvisorForm).GetField("focusPicker",Flags).GetValue(f);
        Verify(metrics["Gold"].Text=="8,513" && focus.SelectedItem.ToString()=="Mining" && values["Health"].Visible && values["Bank"].Text.StartsWith("127") && values["Tools"].Text.Contains("12 Copper Bars"),"new telemetry");
        Verify(metrics["Uptime"].Text=="00:22:03","session time includes seconds");
        clock+=1000;
        f.RefreshData();
        Verify(metrics["Uptime"].Text=="00:22:04","session time advances on the same snapshot");
        clock=86401000;
        f.RefreshData();
        Verify(metrics["Uptime"].Text=="24:00:00","session time preserves hours across days");
        var options=AutomationOptions.Parse("Priority=GP per hour\nGoldTarget=12000\nSales=0\nSellOtherSurplus=1\nBankBuyAt=9\nBankPrepareAt=2",850);
        var restored=AutomationOptions.Parse(options.Serialize(),0);
        Verify(restored.Priority=="GP per hour" && restored.GoldTarget==12000 && restored.GoldFloor==850 &&
            !restored.Sales && restored.SellOtherSurplus && restored.BankPrepareAt==9 && restored.Tools,"configuration round trip and migration");
        using(var check=new System.Windows.Forms.Timer{Interval=90}) {
            Form about=null;
            string credit=null,releaseHistory=null;
            check.Tick+=(o,e)=>{
                var history=Application.OpenForms.Cast<Form>().FirstOrDefault(form=>form.Text=="Version history");
                if(history!=null) {
                    var notes=AllControls(history).OfType<RichTextBox>().Single();
                    Verify(notes.ReadOnly,"changelog is read-only");
                    releaseHistory=notes.Text;
                    check.Stop();
                    history.Close();
                    return;
                }
                about=Application.OpenForms.Cast<Form>().FirstOrDefault(form=>form.Text=="About Melvor Pilot");
                if(about==null)return;
                credit=AllControls(about).OfType<Label>().Select(row=>row.Text)
                    .FirstOrDefault(text=>text=="Version "+PilotSession.Build);
                AllControls(about).OfType<Button>().Single(button=>button.Text=="Version history").PerformClick();
                about.Close();
            };
            check.Start();
            typeof(AdvisorForm).GetMethod("ShowWelcome",Flags).Invoke(f,new object[]{false});
            Verify(credit!=null,"About shows the release version");
            Verify(releaseHistory!=null && releaseHistory.Contains(PilotSession.Build+" |") && releaseHistory.Contains("1.0.0") &&
                releaseHistory.Contains("0.9.0-beta") && releaseHistory.Contains("0.1.0-alpha"),"version history extends back to the first alpha");
        }
        var mode=AllControls(f).OfType<PilotSelect>().Single(picker=>picker.AccessibleName=="Automation mode");
        Verify(mode.Visible && mode.CanSelect,"mode selector is accessible on the dashboard");
        mode.PerformClick();
        var modeMenu=MenuFor(mode);
        Verify(modeMenu.Visible && modeMenu.BackColor==PilotPalette.Surface,"mode menu opens in the dark palette");
        modeMenu.Close(ToolStripDropDownCloseReason.Keyboard);
        SelectMenuItem(mode,"Mastery");
        f.RefreshData();
        Verify((string)mode.SelectedItem=="Mastery","Mastery is saved and restored on refresh");
        SelectMenuItem(mode,"GP per hour");
        using(var dialogCheck=new System.Windows.Forms.Timer{Interval=90}){
            Form checkedForm=null;
            dialogCheck.Tick+=(o,e)=>{
                checkedForm=Application.OpenForms.Cast<Form>().FirstOrDefault(form=>form.Text=="Automation preferences");
                if(checkedForm==null)return;
                dialogCheck.Stop();
                var tabs=AllControls(checkedForm).OfType<PilotTabs>().Single();
                var apply=AllControls(checkedForm).OfType<Button>().Single(button=>button.Text=="Apply preferences");
                AllControls(tabs).OfType<Button>().Single(button=>button.Text=="Passive").PerformClick();
                var ranching=AllControls(checkedForm).OfType<CheckBox>().Single(check=>check.Text=="Maintain Ranching animals and enclosures");
                var animalPurchases=AllControls(checkedForm).OfType<CheckBox>().Single(check=>check.Text=="Buy Ranching animals automatically");
                Verify(ranching.Checked && animalPurchases.Enabled && !animalPurchases.Checked &&
                    !AutomationOptions.Parse("Ranching=1",0).BuyRanchAnimals,"new and existing profiles default to manual animal purchases");
                ranching.Checked=false;
                var ranchUpgrade=AllControls(checkedForm).OfType<CheckBox>().Single(c=>c.Text=="Build and upgrade Ranching facilities");
                var farmUpkeep=AllControls(checkedForm).OfType<CheckBox>().Single(c=>c.Text=="Maintain Farming plots and crops");
                var backgroundUpkeep=AllControls(checkedForm).OfType<CheckBox>()
                    .Single(c=>c.Text=="Tend passive skills while another skill is focused");
                Verify(backgroundUpkeep.Checked,"background passive upkeep defaults to enabled");
                backgroundUpkeep.Checked=false;
                var farmUpgrade=AllControls(checkedForm).OfType<CheckBox>().Single(c=>c.Text=="Build and upgrade Farming plots");
                Verify(ranchUpgrade.Checked && animalPurchases.Enabled && farmUpkeep.Checked && farmUpgrade.Checked,
                    "maintenance, upgrades, and animal purchases have independent controls");
                farmUpgrade.Checked=false;
                animalPurchases.Checked=true;
                Verify(Within(checkedForm,apply) && Within(checkedForm,tabs),"preferences fit at their default size");
                Capture(checkedForm,"DashboardAutomationPreview.png");
                checkedForm.Size=checkedForm.MinimumSize;
                checkedForm.PerformLayout();
                var heading=AllControls(checkedForm).OfType<Label>().Single(control=>control.Text=="Character: Test");
                Verify(Within(checkedForm,apply) && Within(checkedForm,tabs) && Within(checkedForm,heading),"preferences fit at their minimum size");
                AllControls(tabs).OfType<Button>().Single(button=>button.Text=="Goals").PerformClick();
                Verify(!AllControls(checkedForm).OfType<PilotSelect>().Any(picker=>picker.AccessibleName=="Automation mode"),
                    "mode is no longer in Preferences");
                var risky=AllControls(checkedForm).OfType<PilotSelect>().Single(picker=>picker.AccessibleName=="Activities that can cost HP");
                AllControls(tabs).OfType<Button>().Single(button=>button.Text=="Safety").PerformClick();
                Verify(tabs.SelectedIndex==3 && risky.Visible,"Safety tab shows its preferences");
                SelectMenuItem(risky,"Agility only");
                apply.PerformClick();
            };
            dialogCheck.Start();
            AllControls(f).OfType<Button>().Single(button=>button.Text=="Preferences").PerformClick();
            Verify(checkedForm!=null && checkedForm.IsDisposed,"closing preferences disposes the dialog");
            var saved=AutomationOptions.Parse(File.ReadAllText(Path.Combine(root,AutomationOptions.FileName)),0);
            Verify(saved.Priority=="GP per hour" && !saved.Thieving && saved.Agility && saved.BuyRanchAnimals && !saved.Ranching && saved.RanchingUpgrades &&
                saved.Farming && !saved.FarmingUpgrades && !saved.TendPassiveSkillsDuringFocus,
                "selected priority, HP activities, and animal purchases save");
        }
        var more=AllControls(f).OfType<Button>().Single(button=>button.Text=="More");
        more.PerformClick();
        var actions=more.ContextMenuStrip;
        Verify(actions.Visible && actions.BackColor==PilotPalette.Surface &&
            actions.Items.OfType<ToolStripMenuItem>().Any(item=>item.Text=="Check for updates"),"More menu includes update checks");
        Capture(actions,"PilotMorePreview.png");
        actions.Close();
        using(var check=new System.Windows.Forms.Timer{Interval=90}) {
            bool checkedUpdate=false;
            check.Tick+=(o,e)=>{
                var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(form=>form.Text=="Melvor Pilot updates");
                if(dialog==null)return;
                check.Stop();
                Verify(AllControls(dialog).OfType<Label>().Any(control=>control.Text=="This build is up to date."),
                    "updater reports that the installed build is current");
                Verify(!AllControls(dialog).OfType<Button>().Single(control=>control.Text=="Install update").Enabled,
                    "current build cannot be installed again");
                var automatic=AllControls(dialog).OfType<CheckBox>().Single();
                Verify(!automatic.Checked,"automatic installation is opt-in");
                automatic.Checked=true;
                Verify(File.ReadAllText(Path.Combine(root,"auto-install-updates.txt")).Trim()=="1","automatic update preference saves");
                checkedUpdate=true;
                dialog.Close();
            };
            check.Start();
            f.ShowUpdateDialog(()=>System.Threading.Tasks.Task.FromResult<PilotUpdates.Release>(null));
            Verify(checkedUpdate,"updater panel was exercised");
        }
        using(var check=new System.Windows.Forms.Timer{Interval=90}) {
            bool opened=false;
            check.Tick+=(o,e)=>{
                var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(form=>form.Text=="Action queue");
                if(dialog==null)return;
                check.Stop();
                AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Live plan").PerformClick();
                Verify(AllControls(dialog).OfType<TextBox>().Single(box=>box.AccessibleName=="Current decision and forecasts").Visible,
                    "live plan has a dedicated tab");
                Capture(dialog,"LivePlanPreview.png");
                AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Queue").PerformClick();
                Capture(dialog,"GoalQueuePreview.png");
                var queueActions=AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Queue actions");
                queueActions.PerformClick();
                Verify(queueActions.ContextMenuStrip.Visible && queueActions.ContextMenuStrip.Items.OfType<ToolStripMenuItem>()
                    .Any(item=>item.Text=="Add goals from template"),"queue actions include templates");
                queueActions.ContextMenuStrip.Close();
                SelectMenuItem(AllControls(dialog).OfType<PilotSelect>().Single(box=>box.AccessibleName=="Goal type"),"Stockpile");
                var goalTargets=AllControls(dialog).OfType<PilotSearch>().Single(box=>box.AccessibleName=="Goal name or ID");
                goalTargets.PerformClick();
                var popup=(ToolStripDropDown)typeof(PilotSearch).GetField("popup",Flags).GetValue(goalTargets);
                var query=(TextBox)typeof(PilotSearch).GetField("query",Flags).GetValue(goalTargets);
                var results=(ListBox)typeof(PilotSearch).GetField("results",Flags).GetValue(goalTargets);
                Verify(popup.Visible && query.Focused && results.BackColor==PilotPalette.Surface,"goal search opens dark and focuses its search field");
                query.Text="NoSuchItem";
                Verify(results.Items.Count==0,"unmatched queries clear search results");
                query.Text="MelvorBase:CopperBar";
                Verify(results.Items.Count==1 && results.SelectedItem.ToString()=="Copper Bar","search matches by item ID");
                Capture(popup,"PilotSearchPreview.png");
                typeof(PilotSearch).GetMethod("HandleSearchKey",Flags).Invoke(goalTargets,new object[]{new KeyEventArgs(Keys.Enter)});
                Verify(!popup.Visible && goalTargets.SelectedItem.ToString()=="Copper Bar","Enter selects a search result");
                AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Add goal").PerformClick();
                AllControls(dialog).OfType<CheckBox>().Single(box=>box.Text.StartsWith("Queue only")).Checked=true;
                AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Save queue").PerformClick();
                string queuePath=Path.Combine(root,GoalWorkspace.QueueFile);
                var originalGoal=GoalWorkspace.Parse(File.ReadAllText(queuePath)).Single();
                var list=AllControls(dialog).OfType<ListBox>().Single(box=>box.AccessibleName=="Goal queue");
                var edit=AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Edit");
                edit.PerformClick();
                Verify(goalTargets.SelectedItem.ToString()=="Copper Bar","the selected goal opens in place");
                var quantity=AllControls(dialog).OfType<NumericUpDown>().Single();
                quantity.Value=3;
                var apply=AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Apply goal edit");
                var saveQueue=AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Save queue");
                Verify(apply.BackColor==PilotPalette.Accent && saveQueue.BackColor==PilotPalette.Surface,
                    "applying the goal edit is the primary action while editing");
                apply.PerformClick();
                Verify(apply.Text=="Add goal" && apply.BackColor==PilotPalette.Surface && saveQueue.BackColor==PilotPalette.Accent,
                    "saving the queue becomes the primary action after applying the edit");
                Verify(GoalWorkspace.Parse(File.ReadAllText(queuePath)).Single().Quantity==1,
                    "an edit to a goal only changes the draft");
                AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Save queue").PerformClick();
                string saved=File.ReadAllText(queuePath);
                var changed=GoalWorkspace.Parse(saved).Single();
                Verify(changed.Id!=originalGoal.Id && changed.Quantity==3,"changed goals get fresh progress");
                opened=GoalWorkspace.QueueOnly(saved) && changed.Target=="MelvorBase:CopperBar";
                typeof(Control).GetMethod("OnKeyDown",Flags).Invoke(list,new object[]{new KeyEventArgs(Keys.Delete)});
                Verify(list.Items.Count==0 && GoalWorkspace.Parse(File.ReadAllText(queuePath)).Count==1,
                    "Delete removes the selected draft row without changing the saved queue");
                AllControls(dialog).OfType<Button>().Single(button=>button.Text=="Save queue").PerformClick();
                dialog.Close();
            };
            check.Start();
            AllControls(f).OfType<Button>().Single(button=>button.Text=="Action queue").PerformClick();
            Verify(opened,"workspace saves the goal and Queue only mode together");
        }
        SelectMenuItem(focus,"Thieving");
        string queue=Path.Combine(root,"commands");
        using(var bitmap=new System.Drawing.Bitmap(f.Width,f.Height)){
            f.PerformLayout();
            f.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height));
            bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DashboardPreview.png"));
        }
        f.SendCommand("PAUSE"); f.SendCommand("RESUME");
        var queued=Directory.GetFiles(queue,"*.cmd").OrderBy(path=>path,StringComparer.Ordinal).ToArray();
        Verify(queued.Select(path=>File.ReadAllLines(path)[1]).SequenceEqual(new[]{"FOCUS=Thieving","PAUSE","RESUME"}),"ordered command queue");
        var ack=Path.GetFileNameWithoutExtension(queued[2]);
        f.WindowState=FormWindowState.Minimized;
        File.WriteAllText(temp,snapshot+"State=Running\nActivity=Continued while minimized\nConnectionId=mock-game\nAckId="+ack+"\nAck=Resume acknowledged");
        f.RefreshData();
        Verify(label("activity").Text=="Continued while minimized"&&values["Ack"].Text=="Resume acknowledged"&&!label("connection").Text.Contains("pending"),"minimized dashboard and acknowledged command");
        f.WindowState=FormWindowState.Normal;
        var originalSize=f.ClientSize;
        f.ClientSize=new System.Drawing.Size(560,500);
        f.PerformLayout();
        Verify(AllControls(f).OfType<Button>().Any(b=>b.Text=="Action queue" && b.Visible && b.CanSelect),
            "narrow dashboard keeps the goal control keyboard accessible");
        foreach(var scale in new[]{1.25f,1.5f}) {
            using(var scaled=new AdvisorForm(()=>false,()=>{})) {
                scaled.ShowInTaskbar=false;scaled.Opacity=0;scaled.Show();scaled.Scale(new System.Drawing.SizeF(scale,scale));
                scaled.PerformLayout();
                var preferences=AllControls(scaled).OfType<Button>().Single(b=>b.Text=="Preferences");
                Verify(preferences.Visible && preferences.CanSelect && scaled.ClientRectangle.IntersectsWith(
                    scaled.RectangleToClient(preferences.RectangleToScreen(preferences.ClientRectangle))),
                    "keyboard-accessible preferences at simulated "+(scale*100)+" percent scaling");
            }
        }
        f.ClientSize=originalSize;
        File.WriteAllText(temp,snapshot+"State=Waiting\nActivity=Waiting\nConnectionId=mock-game\nPurpose=Queue waiting: Mining needs more bank space.\nBlocker=Mining needs more bank space.\nBlockerAction=Free 2 bank slots so Pilot can resume.");
        f.RefreshData();
        Verify(label("attention").Visible && label("attention").Text=="Mining needs more bank space." &&
            label("nowNext").Text.Contains("Free 2 bank slots") && !label("nowGoal").Visible,"actionable blockers appear once with a recovery step");
        File.WriteAllText(temp,snapshot+"State=Paused\nActivity=Stopped by you\nConnectionId=mock-game");f.RefreshData();
        Verify(values["ETA"].Text==""&&!values["ETA"].Visible&&label("connection").Text.StartsWith("Paused"),"pause");
        File.SetLastWriteTimeUtc(temp,DateTime.UtcNow.AddSeconds(-12));f.RefreshData();
        Verify(label("connection").Text=="Disconnected"&&!label("nowGoal").Visible&&!label("attention").Visible,"stale");
        f.SendCommand("PAUSE"); Verify(Directory.GetFiles(queue,"*.cmd").Length==3,"stale command ignored");
        f.Close();
        Verify(PilotSession.Read(sessionPath,out startsPaused)=="","closing Pilot releases its session");
        File.WriteAllText(temp,snapshot+"State=Running\nActivity=Old activity\nConnectionId=mock-game");
        using(var reopened=new AdvisorForm(()=>running,()=>launches++,()=>clock)) {
            reopened.ShowInTaskbar=false;reopened.Opacity=0;reopened.Show();Application.DoEvents();
            reopened.RefreshData();
            var start=(Button)typeof(AdvisorForm).GetField("launch",Flags).GetValue(reopened);
            Verify(start.Visible && start.Text=="Start bot","reopened dashboard ignores the old session ("+start.Text+", visible="+start.Visible+")");
            Verify(PilotSession.Read(sessionPath,out startsPaused)=="","opening Pilot never grants a session");
            start.PerformClick();
            string newSession=PilotSession.Read(sessionPath,out startsPaused,out launchedGame);
            Verify(newSession.Length>0 && newSession!=sessionId && startsPaused && !launchedGame && launches==1,
                "Start bot requests a new session without opening Steam");
            File.WriteAllText(temp,PilotSession.SnapshotHeader+"PilotSession="+newSession+"\nState=Running\nActivity=New activity\nConnectionId=new-connection");
            reopened.RefreshData();
            Verify(!start.Visible,"matching session acknowledgement opens live dashboard");
            reopened.Close();
        }
        Console.WriteLine("PASS fresh sessions, launch opt-in, preferences, version history, and live dashboard.");
      }finally{if(File.Exists(temp))File.Delete(temp);f.Close();}
    }
 }
 static void Verify(bool ok,string message){if(!ok)throw new Exception(message);}
 static bool Within(Form form,Control control) {
    return form.ClientRectangle.Contains(form.RectangleToClient(control.RectangleToScreen(control.ClientRectangle)));
 }
 static void Capture(Control control,string name) {
    using(var image=new System.Drawing.Bitmap(control.Width,control.Height)){
        control.DrawToBitmap(image,new System.Drawing.Rectangle(0,0,image.Width,image.Height));
        image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name));
    }
 }
 static ContextMenuStrip MenuFor(PilotSelect picker) {
    return (ContextMenuStrip)typeof(PilotSelect).GetField("menu",Flags).GetValue(picker);
 }
 static void SelectMenuItem(PilotSelect picker,string text) {
    var menu=MenuFor(picker);
    picker.PerformClick();
    Verify(menu.Visible,"menu opens for "+text);
    menu.Items.Cast<ToolStripMenuItem>().Single(item=>item.Text==text).PerformClick();
    Verify(!menu.Visible && !menu.IsDisposed,"selecting "+text+" closes the menu without disposing it");
 }
 static IEnumerable<Control> AllControls(Control parent){
    foreach(Control child in parent.Controls) {
        yield return child;
        foreach(var descendant in AllControls(child)) yield return descendant;
    }
 }
}

