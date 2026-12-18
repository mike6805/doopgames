using ImGuiNET;

namespace DoopGames.Editor.Panels;

/// <summary>Messages from Log.Info/Warn/Error, script compile errors and exceptions.</summary>
public sealed class ConsolePanel(EditorContext ctx) : Panel(ctx, "Console")
{
    private bool _showInfo = true, _showWarnings = true, _showErrors = true, _collapse = true, _autoScroll = true;
    private int _lastCount;
    private int _selected = -1;
    private string _filter = "";

    protected override void Draw()
    {
        if (ImGui.SmallButton("Clear")) { Log.Clear(); _selected = -1; }
        var entries = Log.Entries;
        int info = entries.Count(e => e.Level == LogLevel.Info);
        int warn = entries.Count(e => e.Level == LogLevel.Warning);
        int err = entries.Count(e => e.Level == LogLevel.Error);
        ImGui.SameLine(); ImGui.Checkbox($"Info ({info})", ref _showInfo);
        ImGui.SameLine(); ImGui.Checkbox($"Warnings ({warn})", ref _showWarnings);
        ImGui.SameLine(); ImGui.Checkbox($"Errors ({err})", ref _showErrors);
        ImGui.SameLine(); ImGui.Checkbox("Collapse", ref _collapse);
        Gui.Tooltip("Show repeated messages once, with a count.");
        ImGui.SameLine(); ImGui.Checkbox("Auto-scroll", ref _autoScroll);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        Gui.InputString("##filter", ref _filter, 64);
        ImGui.Separator();

        var rows = new List<(LogEntry entry, int count)>();
        foreach (var e in entries)
        {
            if (e.Level == LogLevel.Info && !_showInfo || e.Level == LogLevel.Warning && !_showWarnings || e.Level == LogLevel.Error && !_showErrors) continue;
            if (_filter.Length > 0 && !e.Message.Contains(_filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (_collapse)
            {
                int idx = rows.FindIndex(r => r.entry.Message == e.Message && r.entry.Level == e.Level);
                if (idx >= 0) { rows[idx] = (rows[idx].entry, rows[idx].count + 1); continue; }
            }
            rows.Add((e, 1));
        }

        float detailsHeight = _selected >= 0 && _selected < rows.Count && rows[_selected].entry.Details != null ? 110 : 0;
        ImGui.BeginChild("log", new System.Numerics.Vector2(0, -detailsHeight));
        for (int i = 0; i < rows.Count; i++)
        {
            var (e, count) = rows[i];
            var color = e.Level switch { LogLevel.Error => Gui.Error, LogLevel.Warning => Gui.Warning, _ => ImGui.GetStyle().Colors[(int)ImGuiCol.Text] };
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            var text = $"[{e.Time:HH:mm:ss}] {e.Message}" + (count > 1 ? $"  (x{count})" : "");
            if (ImGui.Selectable(text + "##" + i, i == _selected)) _selected = i;
            ImGui.PopStyleColor();
            if (ImGui.BeginPopupContextItem())
            {
                if (ImGui.MenuItem("Copy")) ImGui.SetClipboardText(e.Message + (e.Details != null ? "\n" + e.Details : ""));
                ImGui.EndPopup();
            }
        }
        if (_autoScroll && entries.Count != _lastCount) ImGui.SetScrollHereY(1f);
        _lastCount = entries.Count;
        ImGui.EndChild();

        if (detailsHeight > 0)
        {
            ImGui.Separator();
            ImGui.BeginChild("details");
            ImGui.TextWrapped(rows[_selected].entry.Details);
            ImGui.EndChild();
        }
    }
}
