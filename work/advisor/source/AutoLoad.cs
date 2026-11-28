using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using MelvorModLoader;
using GamesByMalcs.Melvor2.CustomControls;
using GamesByMalcs.Melvor2.GameMenus.PauseOverlay;
using GamesByMalcs.Melvor2.MainMenu;
using GamesByMalcs.Melvor2.Saves;

internal sealed class AutoLoad
{
    bool consumed;
    long nextCheck, since;
    (Guid id, DateTime timestamp, ISaveSource source)? seen;
    internal string Status { get; private set; } = "Waiting for the character menu.";
    static readonly PropertyInfo ActiveIdProperty = typeof(SaveManager).GetProperty("ActiveSaveId",
        BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
    static readonly PropertyInfo RowIdProperty = typeof(SaveHeaderView).GetProperty("SaveId",
        BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
    internal static string ActiveId => SaveManager.HasActiveSaveId && ActiveIdProperty?.GetValue(null) is Guid id ? id.ToString("D") : "";

    public void ObserveLoaded() => consumed = true;
    internal void Reset()
    {
        consumed=false;
        seen=null;
        nextCheck=0;
        Status="Waiting for the character menu.";
    }

    static IEnumerable<Node> Descendants(Node node)
    {
        foreach (var child in node.GetChildren()) {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    public void Poll(ModContext ctx)
    {
        if (consumed) return;
        long now = System.Environment.TickCount64;
        if (now < nextCheck) return;
        nextCheck = now + 750;
        try {
            if (GameAccess.CurrentGame != null || SaveManager.HasActiveSaveId) { ObserveLoaded(); return; }
            var tree = ctx.Tree;
            if (tree.Paused) { seen=null; return; }
            var nodes=Descendants(tree.Root).ToArray();
            var panels=nodes.OfType<SaveSelectPanel>().Where(p=>p.IsNodeReady() && p.IsVisibleInTree()).Take(2).ToArray();
            if (panels.Length!=1 || nodes.OfType<Window>().Any(w=>w.Visible && !ReferenceEquals(w,tree.Root)) ||
                nodes.OfType<PanelContainerPopup>().Any(p=>p.IsVisibleInTree()) ||
                nodes.OfType<PauseMenu>().Any(p=>p.IsVisibleInTree())) { seen=null; return; }
            var panel=panels[0];
            string pinned=RuntimeState.Read("character.txt");
            bool pinnedById=Guid.TryParse(RuntimeState.Read("save-id.txt"),out Guid pinnedId);
            var slots=SaveManager.StoredSaves.Where(pair=>pair.Value.HasSave && (!pinnedById || pair.Key==pinnedId)).ToList();
            var rows=Descendants(panel).OfType<SaveHeaderView>().Where(row=>row.IsVisibleInTree()).ToList();

            // Resolve cloud/local copies with the game's own most-recent selection.
            var saves=slots.Select(s=>s.Value.GetMostRecentSave());
            var ordered=saves.Where(s=>s.Item2?.Header!=null && (pinnedById || pinned.Length==0 ||
                string.Equals(s.Item2.Header.CharacterName,pinned,StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(s=>s.Item2.Header.Timestamp).ToList();
            if(ordered.Count==0 || (!pinnedById && pinned.Length>0 && ordered.Count!=1)) {
                Status=ordered.Count==0 ? (pinnedById || pinned.Length>0 ?
                    "Pinned character not found. Check Settings or select a character in the game." : "Waiting for available saves.") :
                    "Several saves match the pinned name. Select your character in the game.";
                seen=null;
                return;
            }
            var (source,save)=ordered[0];
            if(save.Header.IsCorrupt || source?.IsActive!=true ||
                !rows.Any(row=>RowIdProperty?.GetValue(row) is Guid rowId && rowId==save.Id &&
                    Descendants(row).OfType<HoldForActionButton>().Any(b=>b.IsVisibleInTree() && !b.Disabled))) {
                Status="The selected save is unavailable. Waiting for a valid copy.";
                seen=null;
                return;
            }
            if(ordered.Count>1 && ordered[1].Item2.Header.Timestamp==save.Header.Timestamp) {
                Status="Several saves have the same timestamp. Select a character in the game or pin one in Settings.";
                seen=null;
                return;
            }
            var copies=SaveManager.StoredSaves[save.Id].Saves.Values;
            if(copies.Any(c=>c?.Header!=null && c.Header.Timestamp==save.Header.Timestamp && !Equals(c.Header,save.Header))) { seen=null; return; }
            var key=(save.Id,save.Header.Timestamp,source);
            if(seen!=key) { seen=key; since=now; return; }
            if(now-since<2250) return;
            consumed=true;
            Status="Opening "+save.Header.CharacterName+".";
            panel.SaveSelectedHandler(panel,new SaveSelectedEventArgs(save.Id,source));
            RuntimeState.Log("Requested "+save.Header.CharacterName+" through the save selection menu.");
        } catch(Exception error) {
            consumed=true;
            Status="Automatic save selection stopped. Select a character in the game.";
            ctx.Log("Automatic character selection stopped: "+error.Message);
        }
    }
}
