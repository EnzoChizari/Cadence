using WindowsLosslessSwitcher.Models;
using WindowsSourceSwitcher.Core;
using WindowsSourceSwitcher.Tray.Audio;

namespace WindowsSourceSwitcher.Tray;

internal static class TraySourceMenu
{
    internal static void Populate(ToolStripMenuItem menu, IReadOnlyList<PlatformAudioSource> sources,
        SourceSettings settings, IReadOnlyDictionary<string, FavoritePlaybackState> playback, Action<string> select)
    {
        var items = menu.DropDownItems;
        while (items.Count > 0) items[items.Count - 1].Dispose();
        foreach (var row in SourceListPresentation.Build(sources, settings, playback))
        {
            if (!(row.LiveSource?.CanPersist ?? row.CanSelectSaved)) continue;
            var title = row.DisplayName.Replace("&", "&&");
            var item = new ToolStripMenuItem(title, null, (_, _) => select(row.Identity))
            {
                Checked = row.IsMaster,
                ShortcutKeyDisplayString = row.SessionText,
                ToolTipText = row.LiveSource?.ExecutablePath ?? row.Identity
            };
            items.Add(item);
        }
    }

    internal static string Tooltip(SourceSettings settings, AudioFormatCandidate? format)
    {
        var output = format is null ? "Output unavailable" : $"{format.BitDepth}-bit · {SourcePopup.FormatRate(format.SampleRateHz)}";
        var master = settings.SwitchingEnabled ? settings.SelectedSourceDisplayName ?? "No master" : "Switching off";
        var text = $"{Program.ProductName} · {output}\n{master}";
        if (text.Length <= 127) return text;
        var end = char.IsHighSurrogate(text[125]) ? 125 : 126;
        return text[..end] + "…";
    }
}
