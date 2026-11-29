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
[assembly: AssemblyVersion("1.0.3.0")]
[assembly: AssemblyFileVersion("1.0.3.0")]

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
    bool expandedDetails;
    readonly PilotSelect focusPicker = new PilotSelect("All skills","Agility","Astrology","Beastcrafting","Cooking","Crafting",
        "Farming","Firemaking","Fishing","Fletching","Herblore","Hunting","Mining","Ranching","Runecrafting","Smithing",
        "Thieving","Woodcutting") {Width=155};
    readonly PilotSelect modePicker = new PilotSelect(AutomationOptions.Priorities) {Width=146,AccessibleName="Automation mode"};
    readonly ActivityRune rune = new ActivityRune();
    long LegacyGoldFloor()
    {
        long value;
        return long.TryParse(TryReadSetting("gold-floor.txt"),out value)?value:0;
    }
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
        AddRow("Progress","Progress");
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
        var modeLabel=new Label {Text="Mode",AutoSize=true,ForeColor=Secondary,Margin=new Padding(12,13,0,0)};
        modePicker.Margin=new Padding(5,7,8,0);
        modePicker.SelectionChangeCommitted+=(o,e)=>SaveMode();
        buttons.Controls.Add(modeLabel);buttons.Controls.Add(modePicker);
        var automation=new PilotButton {Text="Preferences",AutoSize=true};
        var goals=new PilotButton {Text="Goals and decisions",AutoSize=true};
        StyleButton(goals);
        goals.Click+=(o,e)=>ShowWorkspace();
        StyleButton(automation);
        automation.Click+=(o,e)=>ShowAutomation();
        buttons.Controls.Add(goals);buttons.Controls.Add(automation);
        var more=new PilotButton {Text="More",AutoSize=true};
        StyleButton(more);
        var menu=new PilotMenu();
        more.ContextMenuStrip=menu;
        var detailsCommand=new ToolStripMenuItem("Show session details");
        detailsCommand.Click+=(o,e)=>{
            expandedDetails=!expandedDetails;
            detailsCommand.Text=expandedDetails?"Hide session details":"Show session details";
            RefreshData();
        };
        menu.Items.Add(detailsCommand);
        menu.Items.Add("Activity log",null,(o,e)=>ShowHistory());
        menu.Items.Add("Setup and startup",null,(o,e)=>ShowSettings());
        menu.Items.Add(new ToolStripSeparator());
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
            voidLabel(content,"3. Choose a mode on the dashboard and review your sales limits in Preferences. Automation starts after the character loads unless Start paused is enabled.",10,Secondary);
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
    void RefreshMode()
    {
        modePicker.SelectedItem=ReadProfileOptions(ProfileFile(AutomationOptions.FileName),LegacyGoldFloor()).Priority;
        modePicker.Enabled=Get(workspaceState,"QueueOnly")!="1";
    }

    void SaveMode()
    {
        string mode=modePicker.SelectedItem as string;
        if(mode==null)return;
        string file=ProfileFile(AutomationOptions.FileName);
        var config=ReadProfileOptions(file,LegacyGoldFloor());
        if(config.Priority==mode)return;
        config.Priority=mode;
        try { WriteSetting(file,config.Serialize()); }
        catch(Exception error) {
            MessageBox.Show(this,error.Message,"Save automation mode");
            RefreshMode();
        }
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
            Dictionary<string,string> data;
            var status=PilotSnapshot.Read(lines,PilotSession.Protocol,PilotSession.Build,PilotSession.PairId,out data);
            if(status==PilotSnapshot.Status.WrongProtocol){Waiting("Mod update needed","Update the game connection","Close Melvor. Start Melvor will install the matching mod before launch.");return;}
            if(status==PilotSnapshot.Status.WrongBuild) {
                Waiting("Mod update needed","Melvor is running an older or different Pilot mod",
                    "Close Melvor, then click Start Melvor in Pilot to install the matching mod.");
                return;
            }
            if(status==PilotSnapshot.Status.MissingState){Waiting("Connecting","Waiting for automation","The game has not sent a complete status update yet.");return;}
            string state=data["State"];
            canStartBot=pilotSession==null;
            if(state=="Connecting"){Waiting("Connecting","Waiting for character",startupMessage??Get(data,"Activity"));return;}
            if(pilotSession==null) {
                Waiting("Ready","Bot ready to start",startupMessage??"Melvor is open. Click Start bot to begin a new session.");
                workspaceState=data;
                RefreshMode();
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
            RefreshMode();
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
            saleActions.Visible=liveControl && Get(data,"SaleToken").Length>0 && state!="Paused" && state!="Dry run";
            string blocker=Get(data,"Blocker"), remedy=Get(data,"BlockerAction");
            bool showBlocker=!String.IsNullOrEmpty(blocker) && !saleActions.Visible;
            nowGoal.Text=goal.Length>0?"Goal  "+goal:"";
            nowGoal.Visible=goal.Length>0 && (!showBlocker || !goal.Contains(blocker));
            attention.Text=saleActions.Visible?"Needs attention  Bank sale approval":showBlocker?blocker:"";
            attention.Visible=attention.Text.Length>0;
            string nextText=showBlocker && remedy.Length>0?remedy:following;
            nowNext.Text=nextText.Length>0?"Next  "+nextText:"";
            nowNext.Visible=nextText.Length>0;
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
        RefreshMode();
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

