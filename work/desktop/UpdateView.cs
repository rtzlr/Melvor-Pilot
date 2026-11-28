using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class AdvisorForm
{
    const string AutoUpdateSetting = "auto-install-updates.txt";
    PilotUpdates.Release pendingUpdate;
    Task<PilotUpdates.Release> updateQuery;
    bool updating, showingUpdate;

    internal async void CheckPilotUpdates(bool manual)
    {
        if (updating || showingUpdate || IsDisposed) return;
        if (manual && updateQuery != null && updateQuery.IsCompleted) updateQuery=null;
        if (!manual)
        {
            try { pendingUpdate = await QueryUpdate(); }
            catch (Exception) { return; }
            if (IsDisposed || updating || showingUpdate || pendingUpdate == null) return;
            if (OptionEnabled(AutoUpdateSetting))
            {
                TryInstallPendingUpdate();
                return;
            }
        }
        ShowUpdateDialog(QueryUpdate);
    }

    Task<PilotUpdates.Release> QueryUpdate()
    {
        if (updateQuery == null || updateQuery.IsFaulted || updateQuery.IsCanceled)
            updateQuery = PilotUpdates.Check();
        return updateQuery;
    }

    void TryInstallPendingUpdate()
    {
        if (updating || showingUpdate || pendingUpdate == null || gameRunning() || !OptionEnabled(AutoUpdateSetting)) return;
        var release = pendingUpdate;
        pendingUpdate = null;
        InstallPilotUpdate(release,this);
    }

    internal void ShowUpdateDialog(Func<Task<PilotUpdates.Release>> check)
    {
        using (var dialog = new Form {
            Text="Melvor Pilot updates",Icon=Icon,ClientSize=new Size(555,220),
            StartPosition=FormStartPosition.CenterParent,BackColor=Base,ForeColor=Ink,Font=Font,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false
        })
        {
            var root = new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=4};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            voidLabel(root,"Melvor Pilot updates",18,Accent);
            var status = new Label {Dock=DockStyle.Fill,Text="Checking GitHub for updates…"};
            root.Controls.Add(status,0,1);
            var automatic = new CheckBox {
                Text="Automatically install updates when Melvor is closed",AutoSize=true,
                ForeColor=Ink,Checked=OptionEnabled(AutoUpdateSetting)
            };
            automatic.CheckedChanged+=(o,e)=>{
                try { WriteSetting(AutoUpdateSetting,automatic.Checked?"1":"0"); }
                catch (Exception error) { status.Text=error.Message; }
            };
            root.Controls.Add(automatic,0,2);
            var controls=new FlowLayoutPanel {
                Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,8,0,0)
            };
            var close=new PilotButton {Text="Close",AutoSize=true,DialogResult=DialogResult.Cancel};
            var install=new PilotButton {Text="Install update",AutoSize=true,Enabled=false};
            var releases=new PilotButton {Text="GitHub Releases",AutoSize=true};
            StyleButton(close);StyleButton(install,true);StyleButton(releases);
            controls.Controls.Add(close);controls.Controls.Add(install);controls.Controls.Add(releases);
            root.Controls.Add(controls,0,3);
            dialog.Controls.Add(root);
            dialog.CancelButton=close;
            releases.Click+=(o,e)=>{
                try { using(Process.Start(new ProcessStartInfo(PilotUpdates.Releases){UseShellExecute=true})) { } }
                catch(Exception error){status.Text=error.Message;}
            };
            PilotUpdates.Release available=null;
            install.Click+=(o,e)=>{
                if (available==null) return;
                if (gameRunning()) { status.Text="Close Melvor, then click Install update again."; return; }
                pendingUpdate=null;
                dialog.Close();
                InstallPilotUpdate(available,this);
            };
            dialog.Shown+=async (o,e)=>{
                try
                {
                    available=await check();
                    if (dialog.IsDisposed) return;
                    pendingUpdate=available;
                    status.Text=available==null
                        ?"This build is up to date."
                        :"Melvor Pilot "+available.Label+" is available. Installation downloads and verifies the ZIP, then restarts Pilot.";
                    install.Enabled=available!=null;
                }
                catch (Exception error)
                {
                    if (!dialog.IsDisposed) status.Text="The update check could not finish. "+error.Message;
                }
            };
            showingUpdate=true;
            try { dialog.ShowDialog(this); }
            finally { showingUpdate=false; }
        }
    }

    async void InstallPilotUpdate(PilotUpdates.Release release,IWin32Window owner)
    {
        if (updating || gameRunning()) return;
        updating=true;
        string stage=null;
        var progress=new Form {
            Text="Updating Melvor Pilot",Icon=Icon,ClientSize=new Size(410,115),StartPosition=FormStartPosition.CenterParent,
            BackColor=Base,ForeColor=Ink,Font=Font,ShowInTaskbar=false,ControlBox=false,FormBorderStyle=FormBorderStyle.FixedDialog
        };
        try
        {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=2};
            voidLabel(layout,"Downloading and verifying the update…",11,Ink);
            layout.Controls.Add(new ProgressBar {Dock=DockStyle.Top,Style=ProgressBarStyle.Marquee});
            progress.Controls.Add(layout);
            progress.Show(this);
            stage=await PilotUpdates.Stage(release);
            if (IsDisposed) { PilotUpdates.Clean(stage);return; }
            if (gameRunning())
            {
                PilotUpdates.Clean(stage);
                if (OptionEnabled(AutoUpdateSetting)) pendingUpdate=release;
                else MessageBox.Show(owner,"Close Melvor and try again.","Melvor Pilot update");
                return;
            }
            PilotUpdates.LaunchInstaller(stage,release);
            Close();
        }
        catch (Exception error)
        {
            if (stage!=null) PilotUpdates.Clean(stage);
            if (!IsDisposed) MessageBox.Show(owner,error.Message,"Melvor Pilot update");
        }
        finally { progress.Dispose(); updating=false; }
    }
}
