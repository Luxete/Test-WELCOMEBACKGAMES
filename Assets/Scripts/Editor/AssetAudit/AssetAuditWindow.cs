using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace WBG.AssetAudit
{
    /// <summary>
    /// A.1 - Asset audit window (UI Toolkit). Two tabs:
    ///  - Audit:         on-demand audit of the selection / active scene / open prefab.
    ///  - Import checks: problems recorded by the AssetPostprocessor when assets are imported.
    /// </summary>
    public sealed class AssetAuditWindow : EditorWindow
    {
        static readonly Color ErrorColor = new Color(0.87f, 0.31f, 0.31f);
        static readonly Color WarningColor = new Color(0.95f, 0.69f, 0.20f);
        static readonly Color InfoColor = new Color(0.40f, 0.65f, 0.92f);
        static readonly Color OkColor = new Color(0.45f, 0.78f, 0.45f);
        static readonly Color CardColor = new Color(0f, 0f, 0f, 0.16f);
        const int MaxRowsPerCategory = 150;

        AuditSettings _settings;
        int _scopeIndex;
        AuditReport _report;
        bool _showErrors = true, _showWarnings = true, _showInfo = true;
        string _search = string.Empty;

        VisualElement _auditPane, _importsPane;
        VisualElement _summary, _issues, _textures, _importList;
        HelpBox _status;
        Label _importSummary;
        Button _tabAudit, _tabImports;

        [MenuItem("Tools/WBG/Asset Audit")]
        public static void Open()
        {
            var w = GetWindow<AssetAuditWindow>();
            w.titleContent = new GUIContent("Asset Audit");
            w.minSize = new Vector2(480f, 420f);
            w.Show();
        }

        void OnEnable() => AssetAuditStore.Changed += RefreshImports;
        void OnDisable() => AssetAuditStore.Changed -= RefreshImports;

        // ================================================================== layout

        public void CreateGUI()
        {
            _settings = AuditSettings.Load();
            var root = rootVisualElement;
            root.Clear();

            // Toolbar -------------------------------------------------------
            var toolbar = new Toolbar();
            var scope = new DropdownField(new List<string> { "Selection", "Active scene / open prefab" }, _scopeIndex);
            scope.style.minWidth = 200f;
            scope.RegisterValueChangedCallback(_ => _scopeIndex = scope.index);
            toolbar.Add(scope);

            var run = new ToolbarButton(RunAudit) { text = "Run audit" };
            run.style.unityFontStyleAndWeight = FontStyle.Bold;
            toolbar.Add(run);
            toolbar.Add(new ToolbarSpacer { flex = true });

            _tabAudit = new ToolbarButton(() => ShowTab(0)) { text = "Audit" };
            _tabImports = new ToolbarButton(() => ShowTab(1)) { text = "Import checks" };
            toolbar.Add(_tabAudit);
            toolbar.Add(_tabImports);
            root.Add(toolbar);

            // Audit pane ----------------------------------------------------
            _auditPane = new ScrollView();
            _auditPane.style.flexGrow = 1f;
            Pad(_auditPane, 8f);

            _auditPane.Add(BuildSettings());

            _status = new HelpBox("Select GameObjects or prefabs (Hierarchy or Project), then press 'Run audit'.",
                HelpBoxMessageType.Info);
            _status.style.marginTop = 6f;
            _auditPane.Add(_status);

            _summary = new VisualElement();
            _summary.style.flexDirection = FlexDirection.Row;
            _summary.style.flexWrap = Wrap.Wrap;
            _summary.style.marginTop = 8f;
            _auditPane.Add(_summary);

            _auditPane.Add(BuildFilters());

            _issues = new VisualElement();
            _auditPane.Add(_issues);

            _textures = new VisualElement();
            _textures.style.marginTop = 8f;
            _auditPane.Add(_textures);
            root.Add(_auditPane);

            // Imports pane --------------------------------------------------
            _importsPane = BuildImportsPane();
            root.Add(_importsPane);

            ShowTab(0);
            RefreshImports();
        }

        void ShowTab(int index)
        {
            _auditPane.style.display = index == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _importsPane.style.display = index == 1 ? DisplayStyle.Flex : DisplayStyle.None;
            _tabAudit.style.backgroundColor = index == 0 ? new Color(1f, 1f, 1f, 0.12f) : new Color(0f, 0f, 0f, 0f);
            _tabImports.style.backgroundColor = index == 1 ? new Color(1f, 1f, 1f, 0.12f) : new Color(0f, 0f, 0f, 0f);
        }

        VisualElement BuildSettings()
        {
            var f = new Foldout { text = "Thresholds", value = false };
            f.Add(IntField("LOD needed above (triangles)", _settings.lodTriangleThreshold, v => _settings.lodTriangleThreshold = v));
            f.Add(IntField("Expensive shadow caster (triangles)", _settings.expensiveShadowTriangles, v => _settings.expensiveShadowTriangles = v));
            f.Add(FloatField("Tiny object size (m)", _settings.tinyObjectSize, v => _settings.tinyObjectSize = v));
            f.Add(IntField("Instancing: min renderers sharing", _settings.instancingMinCount, v => _settings.instancingMinCount = Mathf.Max(2, v)));
            f.Add(IntField("Max texture size (px)", _settings.maxTextureSize, v => _settings.maxTextureSize = v));
            f.Add(FloatField("Heavy texture (MB)", _settings.textureMemoryWarnMB, v => _settings.textureMemoryWarnMB = v));
            f.Add(IntField("Expensive MeshCollider (triangles)", _settings.meshColliderTriangleWarn, v => _settings.meshColliderTriangleWarn = v));
            f.Add(IntField("Max colliders per object", _settings.maxCollidersPerObject, v => _settings.maxCollidersPerObject = v));
            return f;
        }

        IntegerField IntField(string label, int value, Action<int> set)
        {
            var field = new IntegerField(label) { value = value };
            field.RegisterValueChangedCallback(e => { set(Mathf.Max(0, e.newValue)); _settings.Save(); });
            return field;
        }

        FloatField FloatField(string label, float value, Action<float> set)
        {
            var field = new FloatField(label) { value = value };
            field.RegisterValueChangedCallback(e => { set(Mathf.Max(0f, e.newValue)); _settings.Save(); });
            return field;
        }

        VisualElement BuildFilters()
        {
            var row = Row();
            row.style.marginTop = 10f;
            row.style.marginBottom = 4f;

            var title = new Label("Findings");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.fontSize = 13f;
            title.style.flexGrow = 1f;
            row.Add(title);

            row.Add(FilterToggle("Errors", ErrorColor, true, v => { _showErrors = v; RenderIssues(); }));
            row.Add(FilterToggle("Warnings", WarningColor, true, v => { _showWarnings = v; RenderIssues(); }));
            row.Add(FilterToggle("Info", InfoColor, true, v => { _showInfo = v; RenderIssues(); }));

            var search = new ToolbarSearchField();
            search.style.width = 140f;
            search.RegisterValueChangedCallback(e => { _search = e.newValue ?? string.Empty; RenderIssues(); });
            row.Add(search);
            return row;
        }

        static Toggle FilterToggle(string text, Color color, bool value, Action<bool> onChange)
        {
            var t = new Toggle(text) { value = value };
            t.style.marginRight = 6f;
            t.labelElement.style.color = color;
            t.labelElement.style.minWidth = 0f;
            t.RegisterValueChangedCallback(e => onChange(e.newValue));
            return t;
        }

        VisualElement BuildImportsPane()
        {
            var pane = new VisualElement();
            pane.style.flexGrow = 1f;
            Pad(pane, 8f);

            var info = new HelpBox(
                "An AssetPostprocessor audits every prefab, model and texture when it is imported and lists the problems here. " +
                "Assets without any problem are counted too. Use 'Scan project' to audit what is already in the project.",
                HelpBoxMessageType.Info);
            pane.Add(info);

            var row = Row();
            row.style.marginTop = 6f;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginBottom = 4f;

            var auto = new Toggle("Audit on import") { value = AssetAuditStore.AutoAudit };
            auto.RegisterValueChangedCallback(e => AssetAuditStore.AutoAudit = e.newValue);
            auto.style.flexGrow = 1f;
            row.Add(auto);
            var popup = new Toggle("Open fix popup") { value = AssetAuditStore.AutoPopup };
            popup.RegisterValueChangedCallback(e => AssetAuditStore.AutoPopup = e.newValue);
            row.Add(popup);
            row.Add(new Button(AssetAuditPostprocessor.ScanProject) { text = "Scan project" });
            row.Add(new Button(() => AssetFixWindow.Present(true)) { text = "Review fixes..." });
            row.Add(new Button(() => AssetAuditStore.instance.Clear()) { text = "Clear" });
            pane.Add(row);

            _importSummary = new Label();
            _importSummary.style.marginBottom = 6f;
            _importSummary.style.unityFontStyleAndWeight = FontStyle.Bold;
            pane.Add(_importSummary);

            var scroll = new ScrollView();
            scroll.style.flexGrow = 1f;
            _importList = scroll;
            pane.Add(scroll);
            return pane;
        }

        // ================================================================== audit

        void RunAudit()
        {
            var roots = GatherRoots(out var label);
            if (roots.Count == 0)
            {
                _report = null;
                Render();
                SetStatus(_scopeIndex == 0
                        ? "Nothing selected. Select GameObjects in the Hierarchy or a prefab/model in the Project."
                        : "The active scene is empty.",
                    HelpBoxMessageType.Warning);
                return;
            }

            try
            {
                _report = AuditScanner.Scan(roots, _settings, label, null,
                    (msg, p) => EditorUtility.DisplayProgressBar("Asset Audit", msg, p));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _report = null;
                Render();
                SetStatus("The audit failed: " + e.Message, HelpBoxMessageType.Error);
                return;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            Render();
        }

        List<GameObject> GatherRoots(out string label)
        {
            if (_scopeIndex == 0)
            {
                var selection = Selection.gameObjects.Where(g => g != null).ToList();
                label = selection.Count == 1 ? $"'{selection[0].name}'" : $"{selection.Count} selected objects";
                return selection;
            }

            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot != null)
            {
                label = $"prefab '{stage.prefabContentsRoot.name}'";
                return new List<GameObject> { stage.prefabContentsRoot };
            }

            var scene = SceneManager.GetActiveScene();
            label = $"scene '{scene.name}'";
            return scene.IsValid() ? scene.GetRootGameObjects().ToList() : new List<GameObject>();
        }

        void SetStatus(string text, HelpBoxMessageType type)
        {
            _status.text = text;
            _status.messageType = type;
        }

        // ================================================================== rendering

        void Render()
        {
            _summary.Clear();
            _issues.Clear();
            _textures.Clear();
            if (_report == null) return;

            int errors = _report.Issues.Count(i => i.Severity == AuditSeverity.Error);
            int warnings = _report.Issues.Count(i => i.Severity == AuditSeverity.Warning);
            int infos = _report.Issues.Count(i => i.Severity == AuditSeverity.Info);
            SetStatus($"Audited {_report.ScopeLabel} in {_report.DurationMs:0} ms: {errors} error(s), {warnings} warning(s), {infos} info.",
                errors > 0 ? HelpBoxMessageType.Error : warnings > 0 ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info);

            var s = _report.Stats;
            _summary.Add(Card("GameObjects", s.GameObjects.ToString("N0")));
            _summary.Add(Card("Renderers", $"{s.Renderers:N0}", $"{s.SkinnedRenderers:N0} skinned"));
            _summary.Add(Card("Vertices", s.VerticesLod0.ToString("N0"), $"{s.Vertices:N0} with all LODs"));
            _summary.Add(Card("Triangles", s.TrianglesLod0.ToString("N0"), $"{s.Triangles:N0} with all LODs"));
            _summary.Add(Card("Unique meshes", s.UniqueMeshes.ToString("N0")));
            _summary.Add(Card("Unique materials", s.UniqueMaterials.ToString("N0")));
            _summary.Add(Card("Material slots", s.MaterialSlots.ToString("N0")));
            _summary.Add(Card("Shadow casters", s.ShadowCasters.ToString("N0"), $"of {s.Renderers:N0} renderers"));
            _summary.Add(Card("Colliders", s.Colliders.ToString("N0")));
            _summary.Add(Card("LOD groups", s.LodGroups.ToString("N0")));
            _summary.Add(Card("Texture memory", EditorUtility.FormatBytes(s.TextureMemoryBytes), $"{s.UniqueTextures:N0} textures (estimate)"));
            _summary.Add(Card("SRP Batcher", _report.SrpBatcherEnabled ? "On" : "Off", _report.PipelineName));

            RenderIssues();
            RenderTextures();
        }

        bool PassesFilter(AuditIssue i)
        {
            if (i.Severity == AuditSeverity.Error && !_showErrors) return false;
            if (i.Severity == AuditSeverity.Warning && !_showWarnings) return false;
            if (i.Severity == AuditSeverity.Info && !_showInfo) return false;
            return string.IsNullOrEmpty(_search) ||
                   i.Message.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void RenderIssues()
        {
            if (_issues == null) return;
            _issues.Clear();
            if (_report == null) return;

            var visible = _report.Issues.Where(PassesFilter).ToList();
            if (visible.Count == 0)
            {
                var none = new Label(_report.Issues.Count == 0 ? "No issue found." : "No finding matches the filters.");
                none.style.opacity = 0.7f;
                _issues.Add(none);
                return;
            }

            var groups = visible
                .GroupBy(i => i.Category)
                .OrderByDescending(g => g.Max(i => (int)i.Severity))
                .ThenBy(g => (int)g.Key);

            foreach (var g in groups)
            {
                var foldout = new Foldout
                {
                    text = $"{CategoryTitle(g.Key)} ({g.Count()})",
                    value = g.Any(i => i.Severity >= AuditSeverity.Warning),
                };
                foreach (var issue in g.Take(MaxRowsPerCategory))
                    foldout.Add(BuildIssueRow(issue));
                if (g.Count() > MaxRowsPerCategory)
                    foldout.Add(new Label($"... {g.Count() - MaxRowsPerCategory} more (use the filters)"));
                _issues.Add(foldout);
            }
        }

        VisualElement BuildIssueRow(AuditIssue issue)
        {
            var card = new VisualElement();
            card.style.backgroundColor = CardColor;
            card.style.marginBottom = 4f;
            card.style.borderLeftWidth = 3f;
            card.style.borderLeftColor = ColorOf(issue.Severity);
            Pad(card, 5f);

            var top = Row();
            top.Add(Pill(issue.Severity));

            var message = new Label(issue.Message);
            message.style.flexGrow = 1f;
            message.style.flexShrink = 1f;
            message.style.flexBasis = 0f;
            message.style.whiteSpace = WhiteSpace.Normal;
            top.Add(message);

            if (issue.Targets.Count > 0)
            {
                var targets = issue.Targets;
                var select = new Button(() => SelectTargets(targets))
                {
                    text = targets.Count > 1 ? $"Select all ({targets.Count})" : "Select",
                };
                top.Add(select);
            }
            card.Add(top);

            if (!string.IsNullOrEmpty(issue.Hint))
            {
                var hint = new Label(issue.Hint);
                hint.style.whiteSpace = WhiteSpace.Normal;
                hint.style.opacity = 0.65f;
                hint.style.fontSize = 11f;
                hint.style.marginLeft = 46f;
                card.Add(hint);
            }

            if (issue.Targets.Count > 1)
            {
                var list = new Foldout { text = "Objects", value = false };
                list.style.marginLeft = 40f;
                foreach (var t in issue.Targets.Take(100))
                {
                    var target = t;
                    var line = Row();
                    var name = new Label(DescribeTarget(target));
                    name.style.flexGrow = 1f;
                    line.Add(name);
                    line.Add(new Button(() => SelectTargets(new List<UnityEngine.Object> { target })) { text = "Select" });
                    list.Add(line);
                }
                if (issue.Targets.Count > 100) list.Add(new Label($"... {issue.Targets.Count - 100} more"));
                card.Add(list);
            }
            return card;
        }

        void RenderTextures()
        {
            if (_textures == null) return;
            _textures.Clear();
            if (_report == null || _report.Textures.Count == 0) return;

            var foldout = new Foldout
            {
                text = $"Textures ({_report.Textures.Count}, {EditorUtility.FormatBytes(_report.Stats.TextureMemoryBytes)} estimated)",
                value = false,
            };

            foldout.Add(TextureRow("Name", "Size", "Format", "Memory", "Mips", null, true));
            foreach (var e in _report.Textures.Take(MaxRowsPerCategory))
            {
                var tex = e.Texture;
                foldout.Add(TextureRow(e.Name, $"{e.Width}x{e.Height}", e.Format,
                    EditorUtility.FormatBytes(e.MemoryBytes), e.HasMipmaps ? "yes" : "no",
                    () => SelectTargets(new List<UnityEngine.Object> { tex }), false));
            }
            _textures.Add(foldout);
        }

        static VisualElement TextureRow(string name, string size, string format, string memory, string mips,
            Action select, bool header)
        {
            var row = Row();
            row.style.marginBottom = 1f;

            row.Add(Cell(name, 0f, 1f, header));
            row.Add(Cell(size, 80f, 0f, header));
            row.Add(Cell(format, 130f, 0f, header));
            row.Add(Cell(memory, 70f, 0f, header));
            row.Add(Cell(mips, 40f, 0f, header));

            if (select != null) row.Add(new Button(select) { text = "Select" });
            else { var spacer = new VisualElement(); spacer.style.width = 50f; row.Add(spacer); }
            return row;
        }

        static Label Cell(string text, float width, float grow, bool bold)
        {
            var l = new Label(text);
            if (width > 0f) l.style.width = width;
            l.style.flexGrow = grow;
            l.style.flexShrink = grow > 0f ? 1f : 0f;
            if (grow > 0f) l.style.flexBasis = 0f;
            l.style.overflow = Overflow.Hidden;
            l.style.textOverflow = TextOverflow.Ellipsis;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            return l;
        }

        // ================================================================== import checks

        void RefreshImports()
        {
            if (_importList == null) return;
            _importList.Clear();

            var store = AssetAuditStore.instance;
            var entries = store.Entries;
            var withIssues = new HashSet<string>(entries.Select(e => e.assetPath));
            var clean = store.Audited.Where(p => !withIssues.Contains(p)).OrderBy(p => p).ToList();

            string last = string.IsNullOrEmpty(store.LastAuditedPath)
                ? string.Empty
                : $"  |  last: {store.LastAuditedPath} at {store.LastAuditedTime}";
            _importSummary.text = $"{store.Audited.Count} asset(s) audited: {withIssues.Count} with issues, {clean.Count} clean{last}";

            if (store.Audited.Count == 0)
            {
                var none = new Label("Nothing audited yet. Import an asset or press 'Scan project'.");
                none.style.opacity = 0.7f;
                _importList.Add(none);
                return;
            }

            var groups = entries
                .GroupBy(e => e.assetPath)
                .OrderByDescending(g => g.Max(e => e.severity))
                .ThenBy(g => g.Key);

            foreach (var g in groups)
            {
                var path = g.Key;
                var foldout = new Foldout
                {
                    text = $"{path}  ({g.Count()})",
                    value = g.Any(e => e.severity >= (int)AuditSeverity.Warning),
                };

                var open = new Button(() => SelectAsset(path)) { text = "Select asset" };
                open.style.alignSelf = Align.FlexStart;
                foldout.Add(open);

                foreach (var e in g.OrderByDescending(x => x.severity))
                {
                    var card = new VisualElement();
                    card.style.backgroundColor = CardColor;
                    card.style.marginBottom = 3f;
                    card.style.borderLeftWidth = 3f;
                    card.style.borderLeftColor = ColorOf((AuditSeverity)e.severity);
                    Pad(card, 4f);

                    var top = Row();
                    top.Add(Pill((AuditSeverity)e.severity));
                    var msg = new Label(e.message);
                    msg.style.flexGrow = 1f;
                    msg.style.flexBasis = 0f;
                    msg.style.whiteSpace = WhiteSpace.Normal;
                    top.Add(msg);
                    card.Add(top);

                    if (!string.IsNullOrEmpty(e.hint))
                    {
                        var hint = new Label(e.hint);
                        hint.style.whiteSpace = WhiteSpace.Normal;
                        hint.style.opacity = 0.65f;
                        hint.style.fontSize = 11f;
                        hint.style.marginLeft = 46f;
                        card.Add(hint);
                    }
                    foldout.Add(card);
                }
                _importList.Add(foldout);
            }

            if (clean.Count > 0)
            {
                var cleanFoldout = new Foldout { text = $"Clean assets ({clean.Count})", value = false };
                cleanFoldout.style.marginTop = 6f;
                foreach (var path in clean.Take(MaxRowsPerCategory))
                {
                    var p = path;
                    var line = Row();
                    var ok = new Label("OK");
                    ok.style.width = 44f;
                    ok.style.flexShrink = 0f;
                    ok.style.marginRight = 6f;
                    ok.style.unityTextAlign = TextAnchor.MiddleCenter;
                    ok.style.unityFontStyleAndWeight = FontStyle.Bold;
                    ok.style.fontSize = 9f;
                    ok.style.color = Color.black;
                    ok.style.backgroundColor = OkColor;
                    line.Add(ok);
                    var name = new Label(p);
                    name.style.flexGrow = 1f;
                    line.Add(name);
                    line.Add(new Button(() => SelectAsset(p)) { text = "Select asset" });
                    cleanFoldout.Add(line);
                }
                if (clean.Count > MaxRowsPerCategory)
                    cleanFoldout.Add(new Label($"... {clean.Count - MaxRowsPerCategory} more"));
                _importList.Add(cleanFoldout);
            }
        }

        static void SelectAsset(string path)
        {
            var obj = AssetDatabase.LoadMainAssetAtPath(path);
            if (obj == null) return;
            Selection.activeObject = obj;
            EditorGUIUtility.PingObject(obj);
        }

        // ================================================================== helpers

        static void SelectTargets(IList<UnityEngine.Object> targets)
        {
            var valid = targets.Where(t => t != null).ToArray();
            if (valid.Length == 0) return;

            Selection.objects = valid;
            EditorGUIUtility.PingObject(valid[0]);
            if (!EditorUtility.IsPersistent(valid[0]) && SceneView.lastActiveSceneView != null)
                SceneView.FrameLastActiveSceneView();
        }

        static string DescribeTarget(UnityEngine.Object o)
        {
            if (o == null) return "(destroyed)";
            return o is GameObject go ? AuditUtil.HierarchyPath(go) : $"{o.name} ({o.GetType().Name})";
        }

        static string CategoryTitle(AuditCategory c)
        {
            switch (c)
            {
                case AuditCategory.Integrity: return "Missing references & invalid configuration";
                case AuditCategory.Lod: return "LODs";
                case AuditCategory.Shadows: return "Shadow casters";
                case AuditCategory.Materials: return "Materials";
                case AuditCategory.Instancing: return "GPU instancing";
                case AuditCategory.Textures: return "Textures";
                case AuditCategory.Colliders: return "Colliders";
                default: return c.ToString();
            }
        }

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

        static VisualElement Card(string title, string value, string subtitle = null)
        {
            var c = new VisualElement();
            c.style.width = 118f;
            c.style.marginRight = 6f;
            c.style.marginBottom = 6f;
            c.style.backgroundColor = CardColor;
            c.style.borderTopLeftRadius = 4f;
            c.style.borderTopRightRadius = 4f;
            c.style.borderBottomLeftRadius = 4f;
            c.style.borderBottomRightRadius = 4f;
            Pad(c, 6f);

            var t = new Label(title);
            t.style.fontSize = 10f;
            t.style.opacity = 0.7f;
            c.Add(t);

            var v = new Label(value);
            v.style.fontSize = 16f;
            v.style.unityFontStyleAndWeight = FontStyle.Bold;
            c.Add(v);

            if (!string.IsNullOrEmpty(subtitle))
            {
                var s = new Label(subtitle);
                s.style.fontSize = 9f;
                s.style.opacity = 0.55f;
                c.Add(s);
            }
            return c;
        }

        static VisualElement Row()
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = Align.Center;
            return r;
        }

        static void Pad(VisualElement e, float p)
        {
            e.style.paddingLeft = p;
            e.style.paddingRight = p;
            e.style.paddingTop = p;
            e.style.paddingBottom = p;
        }
    }
}
