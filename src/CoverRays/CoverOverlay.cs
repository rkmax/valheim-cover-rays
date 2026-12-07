using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CoverRays;

// Key handling, the rays, markers and label of the last inspected target, and the watch list.
// Idle cost with nothing shown or watched: one key check per frame.
internal class CoverOverlay : MonoBehaviour
{
    private const float RayWidth = 0.035f;
    private const int RingSegments = 32;

    private static readonly Color Good = new Color(0.2f, 1f, 0.3f, 0.9f);
    private static readonly Color Bad = new Color(1f, 0.2f, 0.2f, 0.9f);

    private static readonly Func<Player, bool> TakeInput =
        AccessTools.MethodDelegate<Func<Player, bool>>(AccessTools.Method(typeof(Player), "TakeInput"));

    private sealed class Watch
    {
        public ZNetView Target;
        public string Name;
        public List<string> Signatures; // one per report
        public List<Checks.Report> Last;
    }

    private readonly List<Watch> _watched = new List<Watch>();
    private readonly List<LineRenderer> _lines = new List<LineRenderer>();
    private ZNetView _shown;
    private string _shownName;
    private List<Checks.Report> _shownReports;
    private float _showUntil;
    private float _nextPoll;
    private Material _material;
    private GUIStyle _style;

    private void Update()
    {
        var player = Player.m_localPlayer;
        if (player == null)
        {
            if (_shownReports != null) Hide();
            _watched.Clear();
            return;
        }

        var key = Plugin.Key.Value;
        if (key != KeyCode.None && ZInput.GetKeyDown(key, false) && TakeInput(player))
            OnPress(Checks.TargetOf(player.GetHoverObject()));

        // Time is up, or the shown target was destroyed or unloaded.
        if (_shownReports != null && (_shown == null || (Plugin.RayDuration.Value > 0f && Time.time >= _showUntil)))
            Hide();

        if ((_shown == null && _watched.Count == 0) || Time.time < _nextPoll) return;
        _nextPoll = Time.time + Plugin.PollInterval.Value;
        if (_shown != null) Redraw();
        Poll();
    }

    private void OnPress(ZNetView target)
    {
        var reports = Checks.Evaluate(target);
        if (reports.Count == 0)
        {
            if (_shownReports != null) Hide();
            else Message(Lang.T("CoverRays: aim at a fire, fermenter, bed, station, smelter, windmill, beehive, wisp lure, plant or egg",
                "CoverRays: apunta a un fuego, fermentador, cama, estación de trabajo, fundición, molino, colmena, señuelo de wisps, planta o huevo"));
            return;
        }

        var name = Checks.NameOf(target);
        var index = _watched.FindIndex(w => w.Target == target);
        if (index >= 0)
        {
            _watched.RemoveAt(index);
            if (_shown == target) Hide();
            Message(name + Lang.T(": no longer watched", ": ya no se vigila"));
            return;
        }

        var sigs = new List<string>();
        var states = new StringBuilder();
        foreach (var r in reports)
        {
            sigs.Add(Signature(r));
            if (states.Length > 0) states.Append("; ");
            states.Append(r.State);
        }
        _watched.Add(new Watch { Target = target, Name = name, Signatures = sigs, Last = reports });
        Message(name + Lang.T(": watching (", ": vigilando (") + states + ")");

        _shown = target;
        _shownName = name;
        _showUntil = Time.time + Plugin.RayDuration.Value;
        Draw(reports);
    }

    private void Poll()
    {
        for (var i = _watched.Count - 1; i >= 0; i--)
        {
            var w = _watched[i];
            if (w.Target == null)
            {
                _watched.RemoveAt(i);
                Message(w.Name + Lang.T(": gone or unloaded, no longer watched", ": ya no está o se descargó, ya no se vigila"));
                continue;
            }
            var reports = Checks.Evaluate(w.Target);
            if (reports.Count != w.Signatures.Count) continue; // ZNetView not valid right now
            for (var j = 0; j < reports.Count; j++)
            {
                var sig = Signature(reports[j]);
                if (sig == w.Signatures[j]) continue;
                Message(w.Name + (reports.Count > 1 ? " (" + reports[j].Kind + ")" : "") + ": " + reports[j].State +
                        Changes(w.Last[j], reports[j]));
                w.Signatures[j] = sig;
            }
            w.Last = reports;
        }
    }

    // What a watch compares: the state, every condition's ok/failing, and tracked information keys.
    private static string Signature(Checks.Report r)
    {
        var sb = new StringBuilder(r.State);
        foreach (var c in r.Conds)
            if (c.Ok.HasValue || c.Key != null)
                sb.Append('|').Append(c.Ok.HasValue ? (c.Ok.Value ? "1" : "0") : c.Key);
        return sb.ToString();
    }

    // The conditions that flipped, with their measured value now.
    private static string Changes(Checks.Report before, Checks.Report now)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < now.Conds.Count && i < before.Conds.Count; i++)
        {
            var a = before.Conds[i];
            var b = now.Conds[i];
            if (b.Ok == a.Ok && b.Key == a.Key) continue;
            sb.Append("; ").Append(b.Name).Append(' ')
                .Append(b.Ok.HasValue ? (b.Ok.Value ? "ok" : Lang.T("FAILING", "FALLA")) : Lang.T("now", "ahora"));
            if (!string.IsNullOrEmpty(b.Value)) sb.Append(" (").Append(b.Value).Append(')');
        }
        return sb.ToString();
    }

    private void Redraw()
    {
        var reports = Checks.Evaluate(_shown);
        if (reports.Count == 0) Hide();
        else Draw(reports);
    }

    private void Draw(List<Checks.Report> reports)
    {
        _shownReports = reports;
        var used = 0;
        foreach (var r in reports)
        {
            if (r.Rays != null)
                for (var i = 0; i < Checks.Dirs.Length; i++)
                {
                    var v = Checks.Dirs[i];
                    var start = r.Rays.Point + v * r.Rays.MinDistance;
                    Segment(used++, start, start + v.normalized * r.Rays.Length[i], r.Rays.Hit[i] == r.Rays.BlockedIsGood);
                }
            foreach (var (a, b, good) in r.Segments)
                Segment(used++, a, b, good);
            foreach (var (c, radius, good) in r.Rings)
                Ring(used++, c, radius, good);
        }
        while (_lines.Count > used)
        {
            Destroy(_lines[_lines.Count - 1].gameObject);
            _lines.RemoveAt(_lines.Count - 1);
        }
    }

    private void Segment(int index, Vector3 a, Vector3 b, bool good)
    {
        var line = LineAt(index, false, 2);
        line.SetPosition(0, a);
        line.SetPosition(1, b);
        Paint(line, good);
    }

    private void Ring(int index, Vector3 c, float radius, bool good)
    {
        var line = LineAt(index, true, RingSegments);
        for (var i = 0; i < RingSegments; i++)
        {
            var t = i * Mathf.PI * 2f / RingSegments;
            line.SetPosition(i, c + new Vector3(Mathf.Cos(t) * radius, 0.05f, Mathf.Sin(t) * radius));
        }
        Paint(line, good);
    }

    private static void Paint(LineRenderer line, bool good)
    {
        var c = good ? Good : Bad;
        line.startColor = c;
        line.endColor = c;
    }

    private LineRenderer LineAt(int index, bool loop, int points)
    {
        while (_lines.Count <= index) _lines.Add(NewLine());
        var line = _lines[index];
        line.loop = loop;
        line.positionCount = points;
        return line;
    }

    private void Hide()
    {
        foreach (var line in _lines)
            if (line != null)
                Destroy(line.gameObject);
        _lines.Clear();
        _shown = null;
        _shownReports = null;
    }

    private void OnGUI()
    {
        if (_shown == null || _shownReports == null) return;
        var cam = Utils.GetMainCamera();
        if (cam == null) return;
        if (_style == null)
            _style = new GUIStyle(GUI.skin.box)
            {
                richText = true, alignment = TextAnchor.UpperLeft, fontSize = 14, wordWrap = false
            };

        foreach (var r in _shownReports)
        {
            var sp = cam.WorldToScreenPoint(r.LabelPoint + Vector3.up * 0.4f);
            if (sp.z <= 0f) continue;

            var sb = new StringBuilder();
            sb.Append("<b>").Append(_shownName).Append("</b> (").Append(r.Kind).Append(")\n");
            sb.Append(Lang.T("State: ", "Estado: ")).Append(Colored(r.Ok, r.State));
            foreach (var c in r.Conds)
            {
                sb.Append('\n').Append(c.Ok.HasValue ? Colored(c.Ok.Value, c.Ok.Value ? "OK  " : "FAIL") : "<color=#aaaaaa>info</color>")
                    .Append("  ").Append(c.Name);
                if (!string.IsNullOrEmpty(c.Value)) sb.Append(": ").Append(c.Value);
            }

            var content = new GUIContent(sb.ToString());
            var size = _style.CalcSize(content);
            GUI.Box(new Rect(sp.x - size.x / 2f, Screen.height - sp.y - size.y, size.x, size.y), content, _style);
        }
    }

    private static string Colored(bool ok, string text)
    {
        return "<color=" + (ok ? "#55ff66" : "#ff5555") + ">" + text + "</color>";
    }

    private LineRenderer NewLine()
    {
        if (_material == null)
        {
            // Drawn on top of geometry, so rays inside walls show.
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            _material = new Material(shader);
            if (_material.HasProperty("_ZTest")) _material.SetInt("_ZTest", 8);
            if (_material.HasProperty("_ZWrite")) _material.SetInt("_ZWrite", 0);
            if (_material.HasProperty("_Cull")) _material.SetInt("_Cull", 0);
            _material.renderQueue = 4000;
        }
        var go = new GameObject("CoverRays_Line");
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = _material;
        line.useWorldSpace = true;
        line.widthMultiplier = RayWidth;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    private static void Message(string text)
    {
        if (MessageHud.instance != null)
            MessageHud.instance.ShowMessage(Plugin.MessageType.Value, text);
    }

    private void OnDestroy()
    {
        Hide();
        if (_material != null) Destroy(_material);
    }
}
