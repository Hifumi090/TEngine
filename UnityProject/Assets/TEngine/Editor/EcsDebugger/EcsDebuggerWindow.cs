#if ODIN_INSPECTOR
using System.Collections.Generic;
using ECS;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

namespace TEngine.Editor
{
    /// <summary>只在 Play Mode 查看 ECS，不通过 GameModule.Ecs 触发懒加载。</summary>
    public sealed class EcsDebuggerWindow : EditorWindow
    {
        private readonly List<EcsNode> _nodes = new();
        private readonly List<(object Value, int Parent)> _rows = new();
        private readonly List<(EcsNode Node, long Version)> _versions = new();
        private readonly Dictionary<System.Type, int> _componentTypes = new();
        private (int Entities, int Components, int Systems)? _baseline;
        private OdinMenuTree _menu;
        private PropertyTree _inspector;
        private object _selected;
        private Vector2 _scroll;
        private double _nextRefresh;
        private int _entityCount;
        private int _componentCount;
        private int _systemCount;

        [MenuItem("TEngine/Debugger/ECS Debugger")]
        private static void Open()
        {
            var window = GetWindow<EcsDebuggerWindow>("ECS Debugger");
            window.minSize = new Vector2(640, 320);
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Clear();
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            Clear();
            Repaint();
        }

        private void Clear()
        {
            Select(null);
            if (OdinMenuTree.ActiveMenuTree == _menu) OdinMenuTree.ActiveMenuTree = null;
            _menu = null;
            _nodes.Clear();
            _rows.Clear();
            _versions.Clear();
            _componentTypes.Clear();
            _baseline = null;
            ECS.SystemInfo.ProfileFrames = false;
            EcsNode.TraceBroadcasts = false;
            _entityCount = _componentCount = _systemCount = 0;
            _nextRefresh = 0;
        }

        private void OnInspectorUpdate()
        {
            if (EditorApplication.isPlaying && EditorApplication.timeSinceStartup >= _nextRefresh)
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("进入 Play Mode 后查看 ECS 节点、实体与系统。", MessageType.Info);
                return;
            }

            // 只在 Layout 阶段换树，保证同一轮 IMGUI 的布局和绘制使用相同的对象。
            if (Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= _nextRefresh)
            {
                Refresh();
                _nextRefresh = EditorApplication.timeSinceStartup + 0.25;
            }

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(EditorApplication.isPaused ? "已暂停" : "运行中", EditorStyles.boldLabel, GUILayout.Width(60));
                GUILayout.Label($"节点 {_nodes.Count}    实体 {_entityCount}    组件 {_componentCount}    系统 {_systemCount}");
                GUILayout.FlexibleSpace();
                EcsNode.TraceBroadcasts = GUILayout.Toggle(EcsNode.TraceBroadcasts,
                    new GUIContent("事件追踪", "每节点仅保留最近 32 条广播的序号和类型"), EditorStyles.toolbarButton);
                ECS.SystemInfo.ProfileFrames = GUILayout.Toggle(ECS.SystemInfo.ProfileFrames,
                    new GUIContent("系统计时", "按实体测量帧回调，启用会增加 Editor 开销"), EditorStyles.toolbarButton);
                if (GUILayout.Button(_baseline.HasValue ? "清除基线" : "记录基线", EditorStyles.toolbarButton))
                    _baseline = _baseline.HasValue ? null : (_entityCount, _componentCount, _systemCount);
                if (GUILayout.Button("刷新", EditorStyles.toolbarButton))
                {
                    _versions.Clear();
                    _nextRefresh = 0;
                }
            }
            if (_baseline is { } baseline)
                EditorGUILayout.LabelField($"相对基线    实体 {_entityCount - baseline.Entities:+#;-#;0}    组件 {_componentCount - baseline.Components:+#;-#;0}    系统 {_systemCount - baseline.Systems:+#;-#;0}");
            if (_menu == null)
            {
                EditorGUILayout.HelpBox("暂无运行中的节点。请在业务中调用 GameModule.Ecs.CreateNode。", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(Mathf.Clamp(position.width * 0.4f, 270, 480))))
                {
                    _menu.DrawMenuTree();
                }
                using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll, EditorStyles.helpBox))
                {
                    _scroll = scroll.scrollPosition;
                    if (Event.current.type == EventType.Layout) Select(_menu.Selection.SelectedValue);
                    if (_componentTypes.Count > 0 && EditorGUILayout.DropdownButton(new GUIContent("按组件类型筛选"), FocusType.Keyboard))
                    {
                        var filters = new GenericMenu();
                        var config = _menu.Config;
                        filters.AddItem(new GUIContent("清除筛选"), false, () => config.SearchTerm = "");
                        foreach (var pair in _componentTypes)
                        {
                            string name = pair.Key.Name;
                            filters.AddItem(new GUIContent($"{name} ({pair.Value})"), false, () => config.SearchTerm = name);
                        }
                        filters.ShowAsContext();
                    }
                    DrawDetails();
                }
            }
        }

        private void Refresh()
        {
            _nodes.Clear();
            if (ModuleSystem.TryGetModule<IEcsModule>(out var ecs)) ecs.GetDebugNodes(_nodes);
            // 同编号节点可以重建；只比较版本号会遗漏这种替换。
            bool changed = _versions.Count != _nodes.Count || (_nodes.Count == 0 && _menu != null);
            for (int i = 0; !changed && i < _nodes.Count; i++)
            {
                changed = !ReferenceEquals(_versions[i].Node, _nodes[i]) ||
                          _versions[i].Version != _nodes[i].StructureVersion;
            }
            if (!changed) return;
            _versions.Clear();
            _componentTypes.Clear();
            _rows.Clear();
            _entityCount = _componentCount = _systemCount = 0;
            foreach (var node in _nodes)
            {
                _versions.Add((node, node.StructureVersion));
                _entityCount += node.AllEntities.Count;
                _systemCount += node.AllSystems.Count;
                AddEntity(node, -1);
            }

            RebuildMenu();
        }

        private void AddEntity(EcsEntity entity, int parent)
        {
            int index = _rows.Count;
            _rows.Add((entity, parent));
            if (entity is EcsNode node)
            {
                int group = _rows.Count;
                _rows.Add((node.AllSystems, index));
                foreach (var system in node.AllSystems.Values) _rows.Add((system, group));
            }
            _componentCount += entity.Components.Count;
            foreach (var pair in entity.Components)
            {
                _componentTypes.TryGetValue(pair.Key, out int count);
                _componentTypes[pair.Key] = count + 1;
                _rows.Add((pair.Value, index));
            }
            foreach (var child in entity.Id2Children.Values) AddEntity(child, index);
        }

        private void RebuildMenu()
        {
            var previous = _menu?.Selection.SelectedValue;
            var config = _menu?.Config ?? new OdinMenuTreeDrawingConfig
            {
                DrawSearchToolbar = true,
                UseCachedExpandedStates = false
            };
            var expanded = new HashSet<object>();
            if (_menu != null)
            {
                if (OdinMenuTree.ActiveMenuTree == _menu) OdinMenuTree.ActiveMenuTree = null;
                foreach (var item in _menu.EnumerateTree(false))
                {
                    if (item.Toggled) expanded.Add(item.Value);
                }
            }

            _menu = _rows.Count == 0 ? null : new OdinMenuTree(false, config);
            if (_menu == null)
            {
                Select(null);
                return;
            }

            var items = new List<OdinMenuItem>(_rows.Count);
            OdinMenuItem selection = null;
            foreach (var (value, parent) in _rows)
            {
                string label = value switch
                {
                    EcsNode node => $"节点 {node.EcsTypeId}   ·   {node.AllEntities.Count} 实体",
                    EcsEntity entity => $"{entity.GetType().Name}  #{entity.Id}",
                    EcsComponent => $"组件  {value.GetType().Name}",
                    Dictionary<System.Type, IEcsSystem> systems => $"系统 ({systems.Count})",
                    _ => value.GetType().Name
                };
                var item = new OdinMenuItem(_menu, label, value);
                if (parent < 0) _menu.MenuItems.Add(item);
                else items[parent].ChildMenuItems.Add(item);
                items.Add(item);
                if (ReferenceEquals(value, previous)) selection = item;
            }
            _menu.UpdateMenuTree();
            foreach (var item in items)
            {
                item.Toggled = expanded.Contains(item.Value) || (previous == null && item.Value is EcsNode);
            }
            var target = selection ?? items[0];
            target.Select(false);
            if (selection == null) target.Toggled = true;
            Select(_menu.Selection.SelectedValue);
        }

        private void Select(object value)
        {
            if (ReferenceEquals(_selected, value)) return;
            _inspector?.Dispose();
            _inspector = null;
            _selected = value;
            _scroll = Vector2.zero;
            if (value is EcsComponent or IEcsSystem || value is EcsEntity and not EcsNode)
            {
                _inspector = PropertyTree.Create(value);
            }
        }

        private void DrawDetails()
        {
            if (_selected == null) return;
            if (_selected is Dictionary<System.Type, IEcsSystem> systems)
            {
                EditorGUILayout.LabelField($"注册系统 ({systems.Count})", EditorStyles.boldLabel);
                foreach (var system in systems.Values)
                {
                    EditorGUILayout.LabelField(system.GetType().Name, system.EntityType.Name);
                }
                return;
            }

            EditorGUILayout.LabelField(_selected.GetType().FullName, EditorStyles.boldLabel);
            if (_selected is EcsEntity entity)
            {
                if (entity.IsDisposed) return;
                EditorGUILayout.LabelField("所属节点", entity.EcsNode.EcsTypeId.ToString());
                EditorGUILayout.LabelField("实体 ID", entity.Id.ToString());
                EditorGUILayout.LabelField("实例 ID", entity.InstanceId.ToString());
                EditorGUILayout.LabelField("帧驱动", entity.Enable && entity.EcsNode.Enable ? "启用" : "暂停");
                EditorGUILayout.LabelField("子实体 / 组件", $"{entity.Id2Children.Count} / {entity.Components.Count}");
                if (entity is EcsNode node)
                {
                    EditorGUILayout.LabelField("Update 系统", CountSystems(node.AllUpdateSystems).ToString());
                    EditorGUILayout.LabelField("FixedUpdate 系统", CountSystems(node.AllFixedUpdateSystems).ToString());
                    EditorGUILayout.LabelField("待加入 / 移出轮询", $"{node.AddEntities.Count} / {node.RemoveEntities.Count}");
                    EditorGUILayout.LabelField("累计创建 / 移除", $"{node.EntitiesCreated} / {node.EntitiesRemoved}");
                    EditorGUILayout.LabelField("Editor 托管堆（全局）", EditorUtility.FormatBytes(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()));
                    EditorGUILayout.LabelField("实体类型（点击筛选）", EditorStyles.boldLabel);
                    foreach (var pair in node.Type2Entities)
                    {
                        if (pair.Value.Count != 0 && GUILayout.Button($"{pair.Key.Name} ({pair.Value.Count})", EditorStyles.linkLabel))
                            _menu.Config.SearchTerm = pair.Key.Name;
                    }
                    EditorGUILayout.LabelField($"节点广播 · 累计 {node.BroadcastCount}", EditorStyles.boldLabel);
                    if (node.RecentBroadcasts != null)
                    {
                        foreach (var message in node.RecentBroadcasts)
                            EditorGUILayout.LabelField($"#{message.Index}", message.Message.Name);
                    }
                }
            }
            if (_selected is EcsComponent component)
            {
                if (component.Entity == null) return;
                EditorGUILayout.LabelField("所属实体", $"{component.Entity.GetType().Name}  #{component.Entity.Id}");
            }
            if (_selected is IEcsSystem systemInfo)
            {
                EditorGUILayout.LabelField("目标实体", systemInfo.EntityType.Name);
                if (systemInfo is IEcsComponentSystem cs) EditorGUILayout.LabelField("目标组件", cs.ComponentType.Name);
                foreach (var owner in _nodes)
                {
                    if (!owner.AllSystems.TryGetValue(systemInfo.GetType(), out var system) ||
                        !ReferenceEquals(system, systemInfo)) continue;
                    EditorGUILayout.LabelField("Update 调用", FrameCalls(owner.AllUpdateSystems, systemInfo));
                    EditorGUILayout.LabelField("FixedUpdate 调用", FrameCalls(owner.AllFixedUpdateSystems, systemInfo));
                    break;
                }
            }
            if (_inspector == null) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("运行时字段 · 只读", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                _inspector.BeginDraw(false);
                try
                {
                    // 排除实体树的内部引用和方法按钮，避免递归绘制父子关系。
                    foreach (var property in _inspector.RootProperty.Children)
                    {
                        var member = property.Info.GetMemberInfo();
                        if (member is System.Reflection.FieldInfo && member.DeclaringType != typeof(EcsEntity))
                            property.Draw();
                    }
                }
                finally
                {
                    _inspector.EndDraw();
                }
            }
        }

        private static string FrameCalls(Dictionary<System.Type, List<ECS.SystemInfo>> groups, IEcsSystem system)
        {
            if (groups.TryGetValue(system.EntityType, out var handlers))
            {
                foreach (var info in handlers)
                {
                    if (!ReferenceEquals(info.System, system)) continue;
                    if (info.ProfiledCalls == 0) return info.FrameCalls.ToString("N0");
                    double us = 1e6 / System.Diagnostics.Stopwatch.Frequency;
                    return $"{info.FrameCalls:N0}  ·  均值 {info.TotalTicks * us / info.ProfiledCalls:F2} μs  ·  峰值 {info.PeakTicks * us:F2} μs";
                }
            }
            return "未注册";
        }

        private static int CountSystems(Dictionary<System.Type, List<ECS.SystemInfo>> groups)
        {
            int count = 0;
            foreach (var handlers in groups.Values) count += handlers.Count;
            return count;
        }
    }
}
#endif
