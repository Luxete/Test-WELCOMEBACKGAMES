using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace WBG.AssetAudit
{
    /// <summary>
    /// The popup that proposes corrections. It lists every problem with the fix, why it is appropriate and a preview of
    /// what would change. The developer ticks what they want and clicks Apply: nothing is modified before that.
    /// </summary>
    public sealed class AssetFixWindow : EditorWindow
    {
        static readonly Color ErrorColor = new Color(0.87f, 0.31f, 0.31f);
        static readonly Color WarningColor = new Color(0.95f, 0.69f, 0.20f);
        static readonly Color InfoColor = new Color(0.40f, 0.65f, 0.92f);
        static readonly Color CardColor = new Color(0f, 0f, 0f, 0.16f);
        const int MaxPreviewLines = 4;

        bool _all;                                   // also list proposals the developer already dismissed
        readonly HashSet<string> _deselected = new HashSet<string>();
        List<FixProposal> _proposals = new List<FixProposal>();

        VisualElement _list;
        Label _header, _result;
        Button _apply, _undo;

        // ================================================================== entry points

        /// <summary>Called after an import: opens the popup only if there is something new to propose.</summary>
        public static void OpenIfNeeded()
        {
            if (!AssetAuditStore.AutoPopup || EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode)
                return;
            if (HasOpenInstances<AssetFixWindow>()) return; // it refreshes itself when the store changes

            bool pending = AuditFixService.BuildProposals(false).Any(p => p.Plan.Applicable);
            if (pending) Present(false);
        }

        [MenuItem("Tools/WBG/Asset Audit - Review fixes")]
        static void MenuOpen() => Present(true);

        public static void Present(bool all)
        {
            bool existed = HasOpenInstances<AssetFixWindow>();
            var w = GetWindow<AssetFixWindow>(true, "Asset Audit - Proposed fixes", true);
            if (all) w._all = true;
            if (!existed)
            {
                var main = EditorGUIUtility.GetMainWindowPosition();
                var size = new Vector2(640f, 540f);
                w.minSize = new Vector2(520f, 360f);
                w.position = new Rect(main.x + (main.width - size.x) * 0.5f, main.y + (main.height - size.y) * 0.5f,
                    size.x, size.y);
            }
            w.Reload();
            w.Focus();
        }

        void OnEnable() => AssetAuditStore.Changed += Reload;
        void OnDisable() => AssetAuditStore.Changed -= Reload;

        void OnDestroy()
        {
            // Closing the popup counts as "not now": do not pop up again for the same problems.
            if (_proposals != null && _proposals.Count > 0) AuditFixService.Acknowledge(_proposals);
        }

        // ================================================================== layout

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            root.style.paddingLeft = 8f;
            root.style.paddingRight = 8f;
            root.style.paddingTop = 8f;
            root.style.paddingBottom = 8f;

            _header = new Label();
            _header.style.whiteSpace = WhiteSpace.Normal;
            _header.style.marginBottom = 6f;
            _header.style.unityFontStyleAndWeight = FontStyle.Bold;
            root.Add(_header);

            var scroll = new ScrollView();
            scroll.style.flexGrow = 1f;
            _list = scroll;
            root.Add(scroll);

            _result = new Label();
            _result.style.whiteSpace = WhiteSpace.Normal;
            _result.style.marginTop = 6f;
            _result.style.opacity = 0.85f;
            root.Add(_result);

            var footer = Row();
            footer.style.marginTop = 8f;

            footer.Add(new Button(() => SetAll(true)) { text = "Select all" });
            footer.Add(new Button(() => SetAll(false)) { text = "Select none" });
            _undo = new Button(OnUndo) { text = "Undo last applied fixes" };
            footer.Add(_undo);

            var spacer = new VisualElement();
            spacer.style.flexGrow = 1f;
            footer.Add(spacer);

            footer.Add(new Button(OnIgnore) { text = "Ignore for now" });
            _apply = new Button(OnApply) { text = "Apply" };
            _apply.style.unityFontStyleAndWeight = FontStyle.Bold;
            footer.Add(_apply);
            root.Add(footer);

            Reload();
        }

        // ================================================================== content

        public void Reload()
        {
            if (_list == null) return;
            _proposals = AuditFixService.BuildProposals(_all);
            Rebuild();
        }

        IEnumerable<FixProposal> Applicable => _proposals.Where(p => p.Plan.Applicable);

        void Rebuild()
        {
            _list.Clear();

            var applicable = Applicable.ToList();
            var skipped = _proposals.Where(p => !p.Plan.Applicable).ToList();
            int assets = applicable.Select(p => p.AssetPath).Distinct().Count();

            _header.text = applicable.Count == 0
                ? "No correction to propose right now."
                : $"{applicable.Count} problem(s) can be corrected in {assets} asset(s). " +
                  "Nothing is modified until you click Apply: read each fix, untick what you do not want.";

            foreach (var group in applicable.GroupBy(p => p.AssetPath).OrderBy(g => g.Key))
            {
                var path = group.Key;
                var foldout = new Foldout { text = path, value = true };
                var open = new Button(() => SelectAsset(path)) { text = "Select asset" };
                open.style.alignSelf = Align.FlexStart;
                foldout.Add(open);
                foreach (var p in group.OrderByDescending(x => x.Entry.severity))
                    foldout.Add(BuildCard(p));
                _list.Add(foldout);
            }

            if (skipped.Count > 0)
            {
                var f = new Foldout { text = $"No automatic fix possible here ({skipped.Count})", value = false };
                foreach (var p in skipped)
                {
                    var l = new Label($"{p.AssetPath}: {p.Entry.message}\n   -> {p.Plan.Reason}");
                    l.style.whiteSpace = WhiteSpace.Normal;
                    l.style.opacity = 0.7f;
                    l.style.marginBottom = 4f;
                    f.Add(l);
                }
                _list.Add(f);
            }

            UpdateButtons();
        }

        VisualElement BuildCard(FixProposal p)
        {
            var e = p.Entry;
            var card = new VisualElement();
            card.style.backgroundColor = CardColor;
            card.style.marginBottom = 5f;
            card.style.borderLeftWidth = 3f;
            card.style.borderLeftColor = ColorOf((AuditSeverity)e.severity);
            card.style.paddingLeft = 6f;
            card.style.paddingRight = 6f;
            card.style.paddingTop = 5f;
            card.style.paddingBottom = 5f;

            var top = Row();
            var toggle = new Toggle { value = !_deselected.Contains(p.Key) };
            var key = p.Key;
            toggle.RegisterValueChangedCallback(ev =>
            {
                if (ev.newValue) _deselected.Remove(key); else _deselected.Add(key);
                UpdateButtons();
            });
            top.Add(toggle);
            top.Add(Pill((AuditSeverity)e.severity));

            var message = new Label(e.message);
            message.style.flexGrow = 1f;
            message.style.flexShrink = 1f;
            message.style.flexBasis = 0f;
            message.style.whiteSpace = WhiteSpace.Normal;
            top.Add(message);
            card.Add(top);

            var fix = new Label("Fix: " + p.Fix.Title);
            fix.style.unityFontStyleAndWeight = FontStyle.Bold;
            fix.style.marginLeft = 26f;
            card.Add(fix);

            var why = new Label("Why: " + p.Fix.Why);
            why.style.whiteSpace = WhiteSpace.Normal;
            why.style.opacity = 0.65f;
            why.style.fontSize = 11f;
            why.style.marginLeft = 26f;
            card.Add(why);

            var changes = p.Plan.Changes;
            foreach (var line in changes.Take(MaxPreviewLines))
            {
                var l = new Label("-  " + line);
                l.style.whiteSpace = WhiteSpace.Normal;
                l.style.fontSize = 11f;
                l.style.marginLeft = 26f;
                card.Add(l);
            }
            if (changes.Count > MaxPreviewLines)
            {
                var more = new Label($"... and {changes.Count - MaxPreviewLines} more change(s)");
                more.style.fontSize = 11f;
                more.style.opacity = 0.65f;
                more.style.marginLeft = 26f;
                card.Add(more);
            }
            return card;
        }

        // ================================================================== actions

        List<FixProposal> Chosen() => Applicable.Where(p => !_deselected.Contains(p.Key)).ToList();

        void UpdateButtons()
        {
            if (_apply == null) return;
            int n = Chosen().Count;
            _apply.text = n > 0 ? $"Apply {n} selected fix(es)" : "Apply";
            _apply.SetEnabled(n > 0);
            _undo.SetEnabled(AuditFixService.CanUndo);
        }

        void SetAll(bool selected)
        {
            foreach (var p in Applicable)
            {
                if (selected) _deselected.Remove(p.Key); else _deselected.Add(p.Key);
            }
            Rebuild();
        }

        void OnApply()
        {
            var chosen = Chosen();
            if (chosen.Count == 0) return;

            var notChosen = Applicable.Where(p => _deselected.Contains(p.Key)).ToList();
            var result = AuditFixService.Apply(chosen);
            AuditFixService.Acknowledge(notChosen); // the developer declined them: do not ask again

            _result.text = $"Applied {result.Applied} fix(es), {result.Failed} failed.\n" +
                           string.Join("\n", result.Lines.Take(8)) +
                           "\nYou can revert this batch with 'Undo last applied fixes' (scene/prefab edits also support Ctrl+Z).";
            Reload();
        }

        void OnUndo()
        {
            _result.text = AuditFixService.UndoLast();
            Reload();
        }

        void OnIgnore()
        {
            AuditFixService.Acknowledge(_proposals);
            _proposals = new List<FixProposal>();
            Close();
        }

        static void SelectAsset(string path)
        {
            var obj = AssetDatabase.LoadMainAssetAtPath(path);
            if (obj == null) return;
            Selection.activeObject = obj;
            EditorGUIUtility.PingObject(obj);
        }

        // ================================================================== helpers

        static Color ColorOf(AuditSeverity s)
        {
            switch (s)
            {
                case AuditSeverity.Error: return ErrorColor;
                case AuditSeverity.Warning: return WarningColor;
                default: return InfoColor;
            }
        }

        static Label Pill(AuditSeverity s)
        {
            var l = new Label(s == AuditSeverity.Error ? "ERROR" : s == AuditSeverity.Warning ? "WARN" : "INFO");
            l.style.width = 44f;
            l.style.flexShrink = 0f;
            l.style.marginRight = 6f;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.fontSize = 9f;
            l.style.color = Color.black;
            l.style.backgroundColor = ColorOf(s);
            l.style.borderTopLeftRadius = 3f;
            l.style.borderTopRightRadius = 3f;
            l.style.borderBottomLeftRadius = 3f;
            l.style.borderBottomRightRadius = 3f;
            return l;
        }

        static VisualElement Row()
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            return r;
        }
    }
}
